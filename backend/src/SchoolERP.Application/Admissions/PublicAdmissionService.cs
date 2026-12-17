using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Attendance;
using SchoolERP.Application.Common;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Admissions;

/// <summary>
/// The unauthenticated admission portal of one school (the controller runs it in that school's context). Families apply,
/// then follow their application with the application number and the tracking code they were sent; nothing else identifies them.
/// </summary>
public sealed class PublicAdmissionService(
    IAppDbContext db, AdmissionSettingsService settings, AdmissionCoreService core, AdmissionTimeline timeline, AdmissionFeeService fees,
    AttendanceCalendar calendar, IClock clock)
{
    private const string NoMatch = "No application matches that number and code.";

    /// <summary>Resolves an active school by its public code (case-insensitive).</summary>
    public static async Task<Guid?> SchoolIdAsync(IAppDbContext db, string code, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length > 30) return null;
        var upper = code.Trim().ToUpperInvariant();
        return await db.Schools.IgnoreQueryFilters().Where(s => s.Code.ToUpper() == upper && s.IsActive).Select(s => (Guid?)s.Id).FirstOrDefaultAsync(ct);
    }

    public async Task<PortalInfo> InfoAsync(CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        var school = await db.Schools.AsNoTracking().FirstAsync(ct);
        var session = await settings.TargetSessionAsync(ct);
        var today = await calendar.TodayAsync(ct);
        var closed = AdmissionMath.ClosedReason(s.PortalOpen, s.OpensOn, s.ClosesOn, today);
        var open = s.Classes.Where(c => c.Open).ToList();
        var ids = open.Select(c => c.ClassId).ToList();
        var classes = await db.Classes.AsNoTracking().Where(c => ids.Contains(c.Id)).Select(c => new { c.Id, c.Name, c.DisplayOrder }).ToListAsync(ct);
        var list = new List<PortalClass>();
        foreach (var c in classes.OrderBy(c => c.DisplayOrder))
        {
            var rule = open.First(r => r.ClassId == c.Id);
            var seats = await core.SeatsAsync(session.Id, c.Id, ct);
            list.Add(new PortalClass(c.Id, c.Name, c.DisplayOrder, rule.MinAgeYears, rule.MaxAgeYears, seats.Left, seats.Left == 0));
        }
        if (closed is null && list.Count == 0) closed = "No classes are open for online admission at the moment.";
        return new PortalInfo(school.Code, school.Name, school.City, school.Phone, school.Email, Guid.TryParse(school.LogoFileId, out var logo) ? logo : null, closed is null, closed,
            session.Name, s.OpensOn, s.ClosesOn, await core.AgeDateAsync(session, ct), s.ApplicationFee, s.ApplicationFee > 0 && s.AllowOnlineFee && await fees.OnlineAvailableAsync(ct),
            list, s.Documents, s.Instructions, s.InstructionsHi);
    }

    public async Task<ApplicationSubmitted> ApplyAsync(PublicApplicationRequest req, CancellationToken ct)
    {
        if (!string.IsNullOrEmpty(req.Website)) throw new BusinessRuleException("The form couldn't be submitted.");   // honeypot
        var s = await settings.GetAsync(ct);
        if (AdmissionMath.ClosedReason(s.PortalOpen, s.OpensOn, s.ClosesOn, await calendar.TodayAsync(ct)) is { } closed) throw new BusinessRuleException(closed);
        var (app, code) = await core.CreateAsync(req.ClassId, req.Form, "online", null, false, null, ct);
        var className = await db.Classes.Where(c => c.Id == app.ClassId).Select(c => c.Name).FirstAsync(ct);
        var url = core.TrackUrl(await core.SchoolCodeAsync(ct), app.ApplicationNumber);
        var fee = app.FeeDue > 0 ? $" Application fee Rs {app.FeeDue:0.##} is due." : "";
        var feeHi = app.FeeDue > 0 ? $" आवेदन शुल्क Rs {app.FeeDue:0.##} देय है।" : "";
        var messaged = await timeline.MessageAsync(app, "Application received",
            $"Application {app.ApplicationNumber} for {app.StudentName} ({className}) received. Tracking code {code}.{fee} Track: {url}",
            $"{app.StudentName} ({className}) का आवेदन {app.ApplicationNumber} प्राप्त हुआ। ट्रैकिंग कोड {code}।{feeHi} देखें: {url}", ct, force: true, secret: code);
        await core.NotifyOfficeAsync("ADMISSION_NEW", "New admission application", $"{app.StudentName} applied online for {className} ({app.ApplicationNumber}).",
            "नया प्रवेश आवेदन", $"{app.StudentName} ने {className} के लिए ऑनलाइन आवेदन किया ({app.ApplicationNumber})।", new { applicationId = app.Id }, ct);
        await db.SaveChangesAsync(ct);
        return new ApplicationSubmitted(app.ApplicationNumber, code, url, app.FeeDue, messaged);
    }

    public async Task EnquireAsync(PublicEnquiryRequest req, CancellationToken ct)
    {
        if (!string.IsNullOrEmpty(req.Website)) return;   // honeypot: pretend it worked
        var mobile = AdmissionMath.Mobile(req.Mobile)!;
        var since = clock.UtcNow.AddDays(-1);
        if (await db.AdmissionEnquiries.CountAsync(e => e.Mobile == mobile && e.CreatedAt > since, ct) >= 3) return;   // same family, already noted today
        string className = "Not sure";
        if (req.ClassId is { } cid) className = await db.Classes.Where(c => c.Id == cid).Select(c => c.Name).FirstOrDefaultAsync(ct) ?? "Not sure";
        var e = new AdmissionEnquiry
        {
            StudentName = req.StudentName.Trim(), ParentName = req.ParentName.Trim(), Mobile = mobile, Email = AdmissionCoreService.Blank(req.Email)?.ToLowerInvariant(),
            ClassId = req.ClassId is not null && className != "Not sure" ? req.ClassId : null, ClassSought = className, Message = AdmissionCoreService.Blank(req.Message),
            Source = "website", Status = "New", NextFollowUpOn = await calendar.TodayAsync(ct)
        };
        db.AdmissionEnquiries.Add(e);
        await core.NotifyOfficeAsync("ADMISSION_ENQUIRY", "New admission enquiry", $"{e.ParentName} asked about {e.ClassSought} for {e.StudentName}. Call {e.Mobile}.",
            "नई प्रवेश पूछताछ", $"{e.ParentName} ने {e.StudentName} के लिए {e.ClassSought} के बारे में पूछा। कॉल करें {e.Mobile}।", new { enquiryId = e.Id }, ct);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// The application for a number + code. Wrong codes are counted; after <see cref="AdmissionMath.MaxTrackingFailures"/> the application is locked
    /// until the family asks for a new code (sent to the registered mobile) or the office issues one.
    /// </summary>
    public async Task<AdmissionApplication> FindAsync(TrackRequest req, CancellationToken ct)
    {
        var number = req.ApplicationNumber.Trim().ToUpperInvariant();
        var app = await db.AdmissionApplications.FirstOrDefaultAsync(a => a.ApplicationNumber == number, ct) ?? throw NotFoundException.Message(NoMatch);
        if (app.TrackingFailures >= AdmissionMath.MaxTrackingFailures)
            throw new ForbiddenException("Too many wrong codes. Use “Get a new code” to receive a fresh code on your registered mobile number.");
        if (!core.CodeMatches(app, req.Code))
        {
            app.TrackingFailures++;
            await db.SaveChangesAsync(ct);
            throw NotFoundException.Message(NoMatch);
        }
        if (app.TrackingFailures > 0) { app.TrackingFailures = 0; await db.SaveChangesAsync(ct); }
        return app;
    }

    public async Task<TrackedApplication> TrackAsync(TrackRequest req, CancellationToken ct) => await ViewAsync(await FindAsync(req, ct), ct);

    public async Task<TrackedApplication> ViewAsync(AdmissionApplication app, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        var school = await core.SchoolNameAsync(ct);
        var cls = await db.Classes.Where(c => c.Id == app.ClassId).Select(c => c.Name).FirstAsync(ct);
        var session = await db.AcademicSessions.Where(x => x.Id == app.AcademicSessionId).Select(x => x.Name).FirstAsync(ct);
        var docs = await (from d in db.AdmissionDocuments.AsNoTracking()
                          join f in db.FileAttachments on d.FileAttachmentId equals f.Id
                          where d.AdmissionApplicationId == app.Id
                          orderby d.CreatedAt
                          select new { d.Id, d.DocumentType, f.FileName, d.IsVerified, d.IsRejected, d.ReviewNote, d.UpdatedAt, d.CreatedAt }).ToListAsync(ct);
        var receipt = app.ApplicationFeePaymentId is { } pid ? await db.AdmissionFeePayments.Where(p => p.Id == pid).Select(p => p.ReceiptNumber).FirstOrDefaultAsync(ct) : null;
        var events = await db.AdmissionActivities.AsNoTracking().Where(a => a.AdmissionApplicationId == app.Id && a.Visible).OrderByDescending(a => a.At)
            .Select(a => new TrackedEvent(a.At, a.Kind, a.Text)).Take(50).ToListAsync(ct);
        var admissionNumber = app.CreatedStudentId is { } sid ? await db.Students.Where(x => x.Id == sid).Select(x => x.AdmissionNumber).FirstOrDefaultAsync(ct) : null;
        var open = AdmissionMath.IsOpen(app.Status);
        var settled = AdmissionCoreService.FeeSettled(app);
        return new TrackedApplication(app.ApplicationNumber, school, app.StudentName, cls, session, app.Status,
            app.Status == AdmissionStatus.Waitlisted ? app.WaitlistPosition : null, app.SubmittedAt, open ? app.InterviewAt : null, open ? app.InterviewNote : null,
            app.Status is AdmissionStatus.Rejected or AdmissionStatus.Approved ? app.DecisionNotes : null, app.FeeDue, app.ApplicationFeePaymentId is not null, app.FeeWaived, receipt,
            open && !settled && s.AllowOnlineFee && await fees.OnlineAvailableAsync(ct), open, open, admissionNumber,
            await core.NeedsAsync(app.Id, ct),
            docs.Select(d => new TrackedDocument(d.Id, d.DocumentType, AdmissionSettingsService.Label(s, d.DocumentType), d.FileName, d.IsVerified, d.IsRejected, d.ReviewNote,
                d.UpdatedAt ?? d.CreatedAt)).ToList(),
            events);
    }

    public async Task<TrackedApplication> UploadAsync(TrackRequest req, string documentType, Stream content, string fileName, string contentType, long length, CancellationToken ct)
    {
        var app = await FindAsync(req, ct);
        if (await db.AdmissionDocuments.CountAsync(d => d.AdmissionApplicationId == app.Id, ct) >= 20) throw new BusinessRuleException("Too many documents on this application.");
        await core.UploadAsync(app, documentType, content, fileName, contentType, length, null, ct);
        return await ViewAsync(app, ct);
    }

    public async Task<FeeCheckoutStart> PayAsync(TrackRequest req, CancellationToken ct)
    {
        var app = await FindAsync(req, ct);
        if (!(await settings.GetAsync(ct)).AllowOnlineFee) throw new BusinessRuleException("Please pay the application fee at the school office.");
        return await fees.StartAsync(app, ct);
    }

    public async Task<TrackedApplication> WithdrawAsync(TrackRequest req, CancellationToken ct)
    {
        var app = await FindAsync(req, ct);
        if (!AdmissionMath.IsOpen(app.Status)) throw new BusinessRuleException("This application can't be withdrawn.");
        var wasWaitlisted = app.Status == AdmissionStatus.Waitlisted;
        var wasApproved = app.Status == AdmissionStatus.Approved;
        app.Status = AdmissionStatus.Withdrawn;
        app.WaitlistPosition = null;
        app.DecidedAt = clock.UtcNow;
        timeline.Add(app.Id, "status", "Application withdrawn by the family.", true, null);
        if (wasWaitlisted) { await db.SaveChangesAsync(ct); await core.RenumberWaitlistAsync(app.AcademicSessionId, app.ClassId, ct); }
        var cls = await db.Classes.Where(c => c.Id == app.ClassId).Select(c => c.Name).FirstAsync(ct);
        await core.NotifyOfficeAsync("ADMISSION_WITHDRAWN", "Application withdrawn", $"{app.StudentName} ({app.ApplicationNumber}, {cls}) withdrew the application.{(wasApproved ? " An offered seat is free again." : "")}",
            "आवेदन वापस लिया गया", $"{app.StudentName} ({app.ApplicationNumber}, {cls}) ने आवेदन वापस लिया।", new { applicationId = app.Id }, ct);
        await db.SaveChangesAsync(ct);
        return await ViewAsync(app, ct);
    }

    /// <summary>"Lost my code": if the mobile matches the application's, a new code goes to that mobile (and email). The answer never says which part was wrong.</summary>
    public async Task ResendCodeAsync(ResendCodeRequest req, CancellationToken ct)
    {
        var number = (req.ApplicationNumber ?? "").Trim().ToUpperInvariant();
        var mobile = AdmissionMath.Mobile(req.Mobile);
        if (number.Length is 0 or > 30 || mobile is null) return;
        var app = await db.AdmissionApplications.FirstOrDefaultAsync(a => a.ApplicationNumber == number && a.ApplicantMobile == mobile, ct);
        if (app is null) return;
        var since = clock.UtcNow.AddHours(-1);
        if (await db.AdmissionActivities.CountAsync(a => a.AdmissionApplicationId == app.Id && a.Kind == "code" && a.At > since, ct) >= 3) return;
        var code = core.NewCode(app);
        timeline.Add(app.Id, "code", "A new tracking code was requested and sent.", false, null);
        await db.SaveChangesAsync(ct);
        var url = core.TrackUrl(await core.SchoolCodeAsync(ct), app.ApplicationNumber);
        await timeline.MessageAsync(app, "Tracking code", $"New tracking code for application {app.ApplicationNumber}: {code}. Track: {url}",
            $"आवेदन {app.ApplicationNumber} का नया ट्रैकिंग कोड: {code}। देखें: {url}", ct, force: true, secret: code);
        await db.SaveChangesAsync(ct);
    }
}
