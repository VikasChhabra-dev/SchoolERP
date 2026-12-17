using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Attendance;
using SchoolERP.Application.Common;
using SchoolERP.Application.Fees;
using SchoolERP.Application.People;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Admissions;

/// <summary>
/// The admission desk (admissions.manage): applications from the portal and walk-ins, review, interview, decisions with seat
/// limits and a numbered waitlist, the application fee, and enrolment, which turns an approved application into a student
/// through the normal admission (numbering, section capacity, parents matched by mobile), copies the documents and puts the
/// student on the class fee structure.
/// </summary>
public sealed class AdmissionOfficeService(
    IAppDbContext db, AdmissionAccess access, AdmissionSettingsService settings, AdmissionCoreService core, AdmissionTimeline timeline, AdmissionFeeService fees,
    StudentService students, DemandEngine engine, AttendanceCalendar calendar, ISpreadsheet sheets, IClock clock,
    AdmissionOptions options)
{
    private Guid Me => access.UserId ?? throw new UnauthorizedAppException("Not signed in.");

    // ---------------- Lists ----------------

    public async Task<IReadOnlyList<AdmissionSessionOption>> SessionsAsync(CancellationToken ct)
    {
        access.EnsureManage();
        var target = await settings.TargetSessionAsync(ct);
        return await db.AcademicSessions.AsNoTracking().OrderByDescending(s => s.StartDate)
            .Select(s => new AdmissionSessionOption(s.Id, s.Name, s.IsCurrent, s.Id == target.Id)).ToListAsync(ct);
    }

    private async Task<IQueryable<AdmissionApplication>> FilteredAsync(ApplicationQuery q, CancellationToken ct)
    {
        var sessionId = q.SessionId ?? (await settings.TargetSessionAsync(ct)).Id;
        var query = db.AdmissionApplications.AsNoTracking().Where(a => a.AcademicSessionId == sessionId);
        if (q.Status is { } st) query = query.Where(a => a.Status == st);
        if (q.ClassId is { } cid) query = query.Where(a => a.ClassId == cid);
        if (q.FeePaid is { } paid)
            query = paid ? query.Where(a => a.FeeDue <= 0 || a.FeeWaived || a.ApplicationFeePaymentId != null)
                         : query.Where(a => a.FeeDue > 0 && !a.FeeWaived && a.ApplicationFeePaymentId == null);
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var term = q.Search.Trim().ToLower();
            var digits = new string(term.Where(char.IsDigit).ToArray());
            query = query.Where(a => a.StudentName.ToLower().Contains(term) || a.ApplicationNumber.ToLower().Contains(term) || (digits.Length >= 4 && a.ApplicantMobile.Contains(digits)));
        }
        return query;
    }

    public async Task<PagedResult<ApplicationListItem>> ListAsync(ApplicationQuery q, CancellationToken ct)
    {
        access.EnsureManage();
        var query = await FilteredAsync(q, ct);
        query = q.Sort switch
        {
            "name" => query.OrderBy(a => a.StudentName),
            "oldest" => query.OrderBy(a => a.SubmittedAt),
            "waitlist" => query.OrderBy(a => a.ClassId).ThenBy(a => a.WaitlistPosition ?? int.MaxValue).ThenBy(a => a.SubmittedAt),
            _ => query.OrderByDescending(a => a.SubmittedAt)
        };
        var total = await query.CountAsync(ct);
        var size = Math.Clamp(q.PageSize, 1, 200);
        var rows = await query.Skip(q.Skip).Take(size).ToListAsync(ct);
        return new PagedResult<ApplicationListItem>(await ItemsAsync(rows, ct), q.Page, size, total);
    }

    private async Task<List<ApplicationListItem>> ItemsAsync(List<AdmissionApplication> rows, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        var ids = rows.Select(r => r.Id).ToList();
        var classIds = rows.Select(r => r.ClassId).Distinct().ToList();
        var classes = await db.Classes.AsNoTracking().Where(c => classIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        var docs = await db.AdmissionDocuments.AsNoTracking().Where(d => ids.Contains(d.AdmissionApplicationId))
            .Select(d => new { d.AdmissionApplicationId, d.DocumentType, d.IsRejected }).ToListAsync(ct);
        var sessions = rows.Select(r => r.AcademicSessionId).Distinct().ToList();
        var starts = await db.AcademicSessions.AsNoTracking().Where(x => sessions.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.StartDate, ct);
        var required = s.Documents.Where(d => d.Required).Select(d => d.Code).ToList();
        return rows.Select(a =>
        {
            var form = AdmissionCoreService.FormOf(a);
            var parent = AdmissionCoreService.Primary(form);
            var mine = docs.Where(d => d.AdmissionApplicationId == a.Id && !d.IsRejected).Select(d => d.DocumentType).ToHashSet();
            var rule = s.Classes.FirstOrDefault(r => r.ClassId == a.ClassId);
            var ageOk = AdmissionMath.AgeProblem(a.DateOfBirth, s.AgeAsOn ?? starts[a.AcademicSessionId], rule?.MinAgeYears, rule?.MaxAgeYears, "") is null;
            return new ApplicationListItem(a.Id, a.ApplicationNumber, a.StudentName, a.DateOfBirth, a.Gender, a.ClassId, classes.GetValueOrDefault(a.ClassId, "?"), a.Status,
                a.WaitlistPosition, parent.FullName, a.ApplicantMobile, a.Source, a.SubmittedAt, a.FeeDue, a.ApplicationFeePaymentId is not null, a.FeeWaived,
                mine.Count, required.Count(r => !mine.Contains(r)), ageOk, a.SiblingStudentId is not null, a.InterviewAt);
        }).ToList();
    }

    public async Task<ApplicationDetail> GetAsync(Guid id, CancellationToken ct)
    {
        access.EnsureManage();
        var a = await db.AdmissionApplications.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Application");
        var s = await settings.GetAsync(ct);
        var session = await db.AcademicSessions.AsNoTracking().FirstAsync(x => x.Id == a.AcademicSessionId, ct);
        var cls = await db.Classes.AsNoTracking().Where(c => c.Id == a.ClassId).Select(c => c.Name).FirstAsync(ct);
        var rule = s.Classes.FirstOrDefault(r => r.ClassId == a.ClassId);
        var ageOn = s.AgeAsOn ?? session.StartDate;
        var docs = await (from d in db.AdmissionDocuments.AsNoTracking()
                          join f in db.FileAttachments on d.FileAttachmentId equals f.Id
                          where d.AdmissionApplicationId == id
                          orderby d.CreatedAt
                          select new { d, f.FileName, f.ContentType, f.SizeBytes }).ToListAsync(ct);
        var payments = await db.AdmissionFeePayments.AsNoTracking().Where(p => p.AdmissionApplicationId == id).OrderByDescending(p => p.CreatedAt)
            .Select(p => new FeePaymentView(p.Id, p.Method, p.Gateway, p.Amount, p.Status, p.CreatedAt, p.PaidAt, p.ReceiptNumber, p.CounterMode, p.Reference, p.FailureReason, p.IsTestMode))
            .ToListAsync(ct);
        var activity = await (from x in db.AdmissionActivities.AsNoTracking()
                              where x.AdmissionApplicationId == id
                              orderby x.At descending
                              select new ActivityView(x.Id, x.At, x.Kind, x.Text, x.Visible, x.UserId == null ? null : db.Users.Where(u => u.Id == x.UserId).Select(u => u.FullName).FirstOrDefault()))
            .Take(200).ToListAsync(ct);
        var sibling = a.SiblingStudentId is { } sid ? await db.Students.Where(x => x.Id == sid).Select(x => x.FirstName + " " + (x.LastName ?? "") + " (" + x.AdmissionNumber + ")").FirstOrDefaultAsync(ct) : null;
        var admissionNo = a.CreatedStudentId is { } stid ? await db.Students.Where(x => x.Id == stid).Select(x => x.AdmissionNumber).FirstOrDefaultAsync(ct) : null;
        var decider = a.ReviewedBy is { } rb ? await db.Users.Where(u => u.Id == rb).Select(u => u.FullName).FirstOrDefaultAsync(ct) : null;
        return new ApplicationDetail(a.Id, a.ApplicationNumber, a.Status, a.AcademicSessionId, session.Name, a.ClassId, cls, AdmissionCoreService.FormOf(a), a.Source, a.SubmittedAt,
            a.WaitlistPosition, a.DecisionNotes, a.DecidedAt, decider, a.InterviewAt, a.InterviewNote, a.FeeDue, a.ApplicationFeePaymentId is not null, a.FeeWaived,
            AdmissionMath.AgeYears(a.DateOfBirth, ageOn), AdmissionMath.AgeProblem(a.DateOfBirth, ageOn, rule?.MinAgeYears, rule?.MaxAgeYears, cls),
            a.SiblingStudentId, sibling?.Replace("  ", " "), a.CreatedStudentId, admissionNo, a.EnquiryId, a.TrackingFailures >= AdmissionMath.MaxTrackingFailures,
            await core.NeedsAsync(id, ct),
            docs.Select(x => new OfficeDocument(x.d.Id, x.d.DocumentType, AdmissionSettingsService.Label(s, x.d.DocumentType), x.d.FileAttachmentId, x.FileName, x.ContentType,
                x.SizeBytes, x.d.IsVerified, x.d.IsRejected, x.d.ReviewNote, x.d.UpdatedAt ?? x.d.CreatedAt)).ToList(),
            payments, activity, await core.SeatsAsync(a.AcademicSessionId, a.ClassId, ct), AdmissionMath.Actions(a.Status));
    }

    private async Task<AdmissionApplication> AppAsync(Guid id, CancellationToken ct) =>
        await db.AdmissionApplications.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Application");

    // ---------------- Walk-ins and edits ----------------

    public async Task<ApplicationDetail> CreateAsync(OfficeApplicationRequest req, CancellationToken ct)
    {
        access.EnsureManage();
        var (app, code) = await core.CreateAsync(req.ClassId, req.Form, "office", req.EnquiryId, req.WaiveFee, Me, ct);
        var url = core.TrackUrl(await core.SchoolCodeAsync(ct), app.ApplicationNumber);
        await timeline.MessageAsync(app, "Application registered",
            $"Application {app.ApplicationNumber} for {app.StudentName} is registered. Tracking code {code}. Track: {url}",
            $"{app.StudentName} का आवेदन {app.ApplicationNumber} दर्ज हुआ। ट्रैकिंग कोड {code}। देखें: {url}", ct, secret: code);
        await db.SaveChangesAsync(ct);
        return await GetAsync(app.Id, ct);
    }

    public async Task<ApplicationDetail> UpdateAsync(Guid id, UpdateApplicationRequest req, CancellationToken ct)
    {
        access.EnsureManage();
        var a = await AppAsync(id, ct);
        if (a.Status is AdmissionStatus.Enrolled) throw new BusinessRuleException("This application is enrolled; edit the student record instead.");
        if (!await db.Classes.AnyAsync(c => c.Id == req.ClassId, ct)) throw new NotFoundException("Class");
        var form = AdmissionCoreService.Clean(req.Form);
        var mobile = AdmissionCoreService.Primary(form).Mobile ?? throw new BusinessRuleException("The main contact needs a 10-digit mobile number.");
        var changes = new List<string>();
        if (a.ClassId != req.ClassId)
        {
            if (a.Status is AdmissionStatus.Approved or AdmissionStatus.Waitlisted) throw new BusinessRuleException("Move the application back to review before changing its class.");
            var names = await db.Classes.Where(c => c.Id == a.ClassId || c.Id == req.ClassId).ToDictionaryAsync(c => c.Id, c => c.Name, ct);
            changes.Add($"class {names[a.ClassId]} → {names[req.ClassId]}");
            a.ClassId = req.ClassId;
        }
        var name = AdmissionCoreService.NameOf(form);
        if (name != a.StudentName) changes.Add($"name {a.StudentName} → {name}");
        if (form.DateOfBirth != a.DateOfBirth) changes.Add($"date of birth {a.DateOfBirth:dd MMM yyyy} → {form.DateOfBirth:dd MMM yyyy}");
        if (mobile != a.ApplicantMobile) changes.Add("contact mobile");
        a.StudentDataJson = JsonSerializer.Serialize(form, AdmissionSettingsService.Json);
        a.StudentName = name;
        a.DateOfBirth = form.DateOfBirth;
        a.Gender = form.Gender;
        a.ApplicantMobile = mobile;
        a.ApplicantEmail = form.Parents.Where(p => p.Email is not null).OrderByDescending(p => p.IsPrimary).Select(p => p.Email).FirstOrDefault();
        timeline.Add(a.Id, "edit", changes.Count == 0 ? "Details updated by the office." : $"Details updated by the office: {string.Join("; ", changes)}.", false, Me);
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    // ---------------- Decisions ----------------

    public async Task<ApplicationDetail> DecideAsync(Guid id, DecisionRequest req, CancellationToken ct)
    {
        access.EnsureManage();
        var a = await AppAsync(id, ct);
        if (!AdmissionMath.Actions(a.Status).Contains(req.Action)) throw new BusinessRuleException($"An application that is {AdmissionMath.StatusText(a.Status, "en").ToLower()} can't be moved that way.");
        var s = await settings.GetAsync(ct);
        var target = AdmissionMath.Target(req.Action);
        var cls = await db.Classes.Where(c => c.Id == a.ClassId).Select(c => c.Name).FirstAsync(ct);
        var before = a.Status;

        if (target == AdmissionStatus.Approved)
        {
            if (s.FeeBeforeDecision && !AdmissionCoreService.FeeSettled(a))
                throw new BusinessRuleException("The application fee isn't paid yet. Record the payment or waive the fee first.");
            var seats = await core.SeatsAsync(a.AcademicSessionId, a.ClassId, ct);
            if (seats.Left is 0) throw new BusinessRuleException($"No seats are left in {cls} ({seats.Offered} offered, {seats.Enrolled} enrolled of {seats.Seats}). Waitlist the application or raise the seats in admission settings.");
        }

        a.Status = target;
        a.ReviewedBy = Me;
        var note = AdmissionCoreService.Blank(req.Note);
        if (target is AdmissionStatus.Approved or AdmissionStatus.Rejected or AdmissionStatus.Waitlisted or AdmissionStatus.Withdrawn)
        {
            a.DecidedAt = clock.UtcNow;
            a.DecisionNotes = note;
        }
        if (target == AdmissionStatus.Waitlisted)
            a.WaitlistPosition = (await db.AdmissionApplications.Where(x => x.AcademicSessionId == a.AcademicSessionId && x.ClassId == a.ClassId && x.Status == AdmissionStatus.Waitlisted && x.Id != a.Id)
                .MaxAsync(x => (int?)x.WaitlistPosition, ct) ?? 0) + 1;
        else a.WaitlistPosition = null;

        var text = target switch
        {
            AdmissionStatus.UnderReview => before is AdmissionStatus.Rejected or AdmissionStatus.Withdrawn ? "Application reopened for review." : "Application is under review.",
            AdmissionStatus.Approved => before == AdmissionStatus.Waitlisted ? "A seat has been offered from the waitlist." : "Admission offered.",
            AdmissionStatus.Rejected => "Application not accepted.",
            AdmissionStatus.Waitlisted => $"Application waitlisted at position {a.WaitlistPosition}.",
            _ => "Application withdrawn by the school."
        };
        timeline.Add(a.Id, "status", note is null ? text : $"{text} {note}", true, Me);
        await db.SaveChangesAsync(ct);
        if (before == AdmissionStatus.Waitlisted || target == AdmissionStatus.Waitlisted) { await core.RenumberWaitlistAsync(a.AcademicSessionId, a.ClassId, ct); await db.SaveChangesAsync(ct); }

        // A seat that was offered is free again: tell the desk who is next on the waitlist.
        if (before == AdmissionStatus.Approved && target != AdmissionStatus.Approved)
        {
            var next = await db.AdmissionApplications.AsNoTracking().Where(x => x.AcademicSessionId == a.AcademicSessionId && x.ClassId == a.ClassId && x.Status == AdmissionStatus.Waitlisted)
                .OrderBy(x => x.WaitlistPosition).Select(x => new { x.Id, x.StudentName, x.ApplicationNumber }).FirstOrDefaultAsync(ct);
            if (next is not null)
                await core.NotifyOfficeAsync("ADMISSION_SEAT_FREE", $"Seat free in {cls}", $"{a.StudentName}'s offer is no longer open. Next on the waitlist: {next.StudentName} ({next.ApplicationNumber}).",
                    $"{cls} में सीट खाली", $"{a.StudentName} का प्रस्ताव अब खुला नहीं है। प्रतीक्षा सूची में अगला: {next.StudentName} ({next.ApplicationNumber})।",
                    new { applicationId = next.Id, freedBy = a.Id }, ct);
        }

        if (req.Notify && target != AdmissionStatus.UnderReview)
        {
            var (en, hi) = target switch
            {
                AdmissionStatus.Approved => ($"Admission offered to {a.StudentName} in {cls} ({a.ApplicationNumber}). Please visit the school with the original documents to complete the admission.{Tail(note)}",
                    $"{a.StudentName} को {cls} में प्रवेश का प्रस्ताव ({a.ApplicationNumber})। प्रवेश पूरा करने के लिए मूल दस्तावेज़ों के साथ विद्यालय आएँ।{Tail(note)}"),
                AdmissionStatus.Rejected => ($"We are unable to offer admission to {a.StudentName} in {cls} ({a.ApplicationNumber}).{Tail(note)}",
                    $"खेद है, {a.StudentName} को {cls} में प्रवेश नहीं दिया जा सका ({a.ApplicationNumber})।{Tail(note)}"),
                AdmissionStatus.Waitlisted => ($"{a.StudentName}'s application {a.ApplicationNumber} for {cls} is on the waitlist at position {a.WaitlistPosition}. We will inform you if a seat becomes available.",
                    $"{a.StudentName} का आवेदन {a.ApplicationNumber} ({cls}) प्रतीक्षा सूची में क्रमांक {a.WaitlistPosition} पर है।"),
                _ => ($"Application {a.ApplicationNumber} for {a.StudentName} has been withdrawn.{Tail(note)}", $"आवेदन {a.ApplicationNumber} ({a.StudentName}) वापस लिया गया।{Tail(note)}")
            };
            await timeline.MessageAsync(a, "Admission update", en, hi, ct);
        }
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    private static string Tail(string? note) => note is null ? "" : $" {note}";

    public async Task<ApplicationDetail> InterviewAsync(Guid id, InterviewRequest req, CancellationToken ct)
    {
        access.EnsureManage();
        var a = await AppAsync(id, ct);
        if (!AdmissionMath.IsOpen(a.Status)) throw new BusinessRuleException("This application is closed.");
        if (req.At is { } at && at.ToUniversalTime() < clock.UtcNow.AddMinutes(-5)) throw new BusinessRuleException("The interaction time is in the past.");
        a.InterviewAt = req.At?.ToUniversalTime();
        a.InterviewNote = AdmissionCoreService.Blank(req.Note);
        if (a.Status == AdmissionStatus.Submitted) a.Status = AdmissionStatus.UnderReview;
        if (a.InterviewAt is { } when)
        {
            var tz = await calendar.TimeZoneAsync(ct);
            var local = TimeZoneInfo.ConvertTimeFromUtc(when, tz);
            var place = a.InterviewNote is null ? "" : $" {a.InterviewNote}";
            timeline.Add(a.Id, "interview", $"Interaction scheduled for {local:dd MMM yyyy, h:mm tt}.{place}", true, Me);
            await db.SaveChangesAsync(ct);
            if (req.Notify)
                await timeline.MessageAsync(a, "Interaction scheduled", $"Interaction for {a.StudentName} ({a.ApplicationNumber}) is on {local:dd MMM yyyy} at {local:h:mm tt}.{place}",
                    $"{a.StudentName} ({a.ApplicationNumber}) की बातचीत {local:dd MMM yyyy} को {local:h:mm tt} बजे है।{place}", ct);
        }
        else timeline.Add(a.Id, "interview", "Interaction cancelled.", true, Me);
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    public async Task<IReadOnlyList<ApplicationListItem>> ReorderWaitlistAsync(WaitlistOrderRequest req, CancellationToken ct)
    {
        access.EnsureManage();
        var session = await settings.TargetSessionAsync(ct);
        var list = await db.AdmissionApplications.Where(a => a.AcademicSessionId == session.Id && a.ClassId == req.ClassId && a.Status == AdmissionStatus.Waitlisted).ToListAsync(ct);
        if (list.Count != req.ApplicationIds.Count || list.Any(a => !req.ApplicationIds.Contains(a.Id)))
            throw new BusinessRuleException("The waitlist changed meanwhile. Refresh and try again.");
        for (var i = 0; i < req.ApplicationIds.Count; i++)
        {
            var a = list.First(x => x.Id == req.ApplicationIds[i]);
            if (a.WaitlistPosition != i + 1) timeline.Add(a.Id, "status", $"Waitlist position changed to {i + 1}.", true, Me);
            a.WaitlistPosition = i + 1;
        }
        await db.SaveChangesAsync(ct);
        return await ItemsAsync(list.OrderBy(a => a.WaitlistPosition).ToList(), ct);
    }

    public async Task<ApplicationDetail> NoteAsync(Guid id, NoteRequest req, CancellationToken ct)
    {
        access.EnsureManage();
        var a = await AppAsync(id, ct);
        timeline.Add(a.Id, "note", req.Text.Trim(), req.Visible, Me);
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    /// <summary>A new tracking code for the family (e.g. lost, or locked after wrong tries); sent to the registered mobile/email.</summary>
    public async Task<ApplicationDetail> ResendCodeAsync(Guid id, CancellationToken ct)
    {
        access.EnsureManage();
        var a = await AppAsync(id, ct);
        var code = core.NewCode(a);
        timeline.Add(a.Id, "code", "New tracking code issued by the office.", false, Me);
        await db.SaveChangesAsync(ct);
        var url = core.TrackUrl(await core.SchoolCodeAsync(ct), a.ApplicationNumber);
        await timeline.MessageAsync(a, "Tracking code", $"New tracking code for application {a.ApplicationNumber}: {code}. Track: {url}",
            $"आवेदन {a.ApplicationNumber} का नया ट्रैकिंग कोड: {code}। देखें: {url}", ct, force: true, secret: code);
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    // ---------------- Documents ----------------

    public async Task<ApplicationDetail> UploadAsync(Guid id, string documentType, Stream content, string fileName, string contentType, long length, CancellationToken ct)
    {
        access.EnsureManage();
        await core.UploadAsync(await AppAsync(id, ct), documentType, content, fileName, contentType, length, Me, ct);
        return await GetAsync(id, ct);
    }

    public async Task<ApplicationDetail> ReviewDocumentAsync(Guid id, Guid documentId, DocumentReviewRequest req, CancellationToken ct)
    {
        access.EnsureManage();
        var a = await AppAsync(id, ct);
        var d = await db.AdmissionDocuments.FirstOrDefaultAsync(x => x.Id == documentId && x.AdmissionApplicationId == id, ct) ?? throw new NotFoundException("Document");
        var label = AdmissionSettingsService.Label(await settings.GetAsync(ct), d.DocumentType);
        d.IsVerified = req.Verified;
        d.IsRejected = !req.Verified;
        d.ReviewNote = req.Verified ? null : req.Note!.Trim();
        d.ReviewedBy = Me;
        timeline.Add(a.Id, "document", req.Verified ? $"{label} checked." : $"{label} needs to be uploaded again: {d.ReviewNote}", true, Me);
        await db.SaveChangesAsync(ct);
        if (!req.Verified)
        {
            var url = core.TrackUrl(await core.SchoolCodeAsync(ct), a.ApplicationNumber);
            await timeline.MessageAsync(a, "Document needed", $"Please upload the {label} again for application {a.ApplicationNumber}: {d.ReviewNote}. {url}",
                $"आवेदन {a.ApplicationNumber} के लिए {label} फिर से अपलोड करें: {d.ReviewNote}। {url}", ct);
            await db.SaveChangesAsync(ct);
        }
        return await GetAsync(id, ct);
    }

    // ---------------- Fee ----------------

    public async Task<ApplicationDetail> RecordFeeAsync(Guid id, CounterFeeRequest req, CancellationToken ct)
    {
        access.EnsureManage();
        await fees.RecordCounterAsync(await AppAsync(id, ct), req, Me, ct);
        return await GetAsync(id, ct);
    }

    public async Task<ApplicationDetail> WaiveFeeAsync(Guid id, WaiveFeeRequest req, CancellationToken ct)
    {
        access.EnsureManage();
        await fees.WaiveAsync(await AppAsync(id, ct), req, Me, ct);
        return await GetAsync(id, ct);
    }

    public async Task<ApplicationDetail> CheckPaymentAsync(Guid id, Guid paymentId, CancellationToken ct)
    {
        access.EnsureManage();
        if (!await db.AdmissionFeePayments.AnyAsync(p => p.Id == paymentId && p.AdmissionApplicationId == id, ct)) throw new NotFoundException("Payment");
        await fees.CheckAsync(paymentId, null, "status-check", ct);
        return await GetAsync(id, ct);
    }

    // ---------------- Enrolment ----------------

    public async Task<IReadOnlyList<SectionChoice>> SectionsAsync(Guid id, CancellationToken ct)
    {
        access.EnsureManage();
        var a = await db.AdmissionApplications.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Application");
        return await db.Sections.AsNoTracking().Where(s => s.AcademicSessionId == a.AcademicSessionId && s.ClassId == a.ClassId).OrderBy(s => s.Name)
            .Select(s => new SectionChoice(s.Id, s.Name, s.Capacity, db.StudentEnrollments.Count(e => e.SectionId == s.Id && e.IsCurrent))).ToListAsync(ct);
    }

    public async Task<EnrolResult> EnrolAsync(Guid id, EnrolRequest req, CancellationToken ct)
    {
        access.EnsureEnrol();
        var s = await settings.GetAsync(ct);
        var a = await db.AdmissionApplications.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Application");
        if (a.Status != AdmissionStatus.Approved) throw new BusinessRuleException("Only approved applications can be enrolled.");
        if (s.FeeBeforeDecision && !AdmissionCoreService.FeeSettled(a)) throw new BusinessRuleException("The application fee isn't paid yet.");
        var section = await db.Sections.AsNoTracking().FirstOrDefaultAsync(x => x.Id == req.SectionId, ct) ?? throw new NotFoundException("Section");
        if (section.ClassId != a.ClassId || section.AcademicSessionId != a.AcademicSessionId)
            throw new BusinessRuleException("Choose a section of the class and session the application is for.");
        var form = AdmissionCoreService.FormOf(a);
        var copy = req.CopyDocuments ?? s.CopyDocumentsOnEnrol;
        var assign = req.AssignFees ?? s.AssignFeesOnEnrol;
        var address = string.Join(", ", new[] { form.Address, form.City, form.PostalCode }.Where(x => !string.IsNullOrWhiteSpace(x)));
        var notes = new List<string>();
        EnrolResult? result = null;

        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            notes.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var admitted = await students.AdmitAsync(new AdmitStudentRequest(req.AdmissionNumber, form.FirstName, form.LastName, form.DateOfBirth, form.Gender, form.BloodGroup,
                address.Length == 0 ? null : address, form.PreviousSchool, form.PenNumber, req.AdmissionDate, section.Id, req.RollNumber,
                form.Parents.Where(p => p.Mobile is not null).Select(p => new AdmitParent(null, p.FullName, p.Mobile, p.Email, p.Occupation, p.Relationship, p.IsPrimary)).ToList()), ct);
            foreach (var p in form.Parents.Where(p => p.Mobile is null))
                notes.Add($"{p.FullName} ({p.Relationship.ToLower()}) was not added as a parent because the form has no mobile number; add them on the student's page.");
            var studentId = admitted.Student.Id;

            var copied = 0;
            if (copy)
            {
                var docs = await (from d in db.AdmissionDocuments where d.AdmissionApplicationId == id && !d.IsRejected
                                  join f in db.FileAttachments on d.FileAttachmentId equals f.Id
                                  select new { d.DocumentType, d.IsVerified, File = f }).ToListAsync(ct);
                foreach (var d in docs)
                {
                    // Same stored bytes, a new record owned by the student (so the student's access rules apply to it).
                    var file = new FileAttachment
                    {
                        StorageKey = d.File.StorageKey, FileName = d.File.FileName, ContentType = d.File.ContentType, SizeBytes = d.File.SizeBytes, Sha256 = d.File.Sha256,
                        OwnerEntityType = "StudentDocument", OwnerEntityId = studentId, MalwareScanned = d.File.MalwareScanned
                    };
                    db.FileAttachments.Add(file);
                    db.StudentDocuments.Add(new StudentDocument { StudentId = studentId, DocumentType = AdmissionSettingsService.Label(s, d.DocumentType), FileAttachmentId = file.Id, IsVerified = d.IsVerified });
                    copied++;
                }
            }

            string? structureName = null;
            if (assign)
            {
                var structure = await db.FeeStructures.AsNoTracking().Where(f => f.AcademicSessionId == a.AcademicSessionId && f.ClassId == a.ClassId && f.IsActive
                        && (f.SectionId == section.Id || f.SectionId == null))
                    .OrderBy(f => f.SectionId == null).Select(f => new { f.Id, f.Name }).FirstOrDefaultAsync(ct);
                if (structure is null) notes.Add("No active fee structure for this class yet; dues will be created when one is set up and generated.");
                else
                {
                    db.StudentFeeAssignments.Add(new StudentFeeAssignment { StudentId = studentId, AcademicSessionId = a.AcademicSessionId, FeeStructureId = structure.Id });
                    await db.SaveChangesAsync(ct);
                    await engine.RecalculateAsync(studentId, a.AcademicSessionId, ct);
                    structureName = structure.Name;
                }
            }

            var app = await db.AdmissionApplications.FirstAsync(x => x.Id == id, ct);
            if (app.Status != AdmissionStatus.Approved) throw new ConflictException("The application changed meanwhile. Refresh and try again.");
            app.Status = AdmissionStatus.Enrolled;
            app.CreatedStudentId = studentId;
            app.EnrolledAt = clock.UtcNow;
            timeline.Add(app.Id, "status", $"Admission completed: admission number {admitted.Student.AdmissionNumber}, {admitted.Student.Current?.ClassName} {admitted.Student.Current?.SectionName}.", true, Me);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            result = new EnrolResult(studentId, admitted.Student.AdmissionNumber, admitted.Student.FullName,
                $"{admitted.Student.Current?.ClassName} {admitted.Student.Current?.SectionName}", admitted.ParentsCreated, admitted.ParentsReused, copied, structureName, notes.ToList());
        });

        var done = await AppAsync(id, ct);
        await timeline.MessageAsync(done, "Admission confirmed", $"Admission of {result!.StudentName} is confirmed: admission number {result.AdmissionNumber}, class {result.Section}. Welcome to the school!",
            $"{result.StudentName} का प्रवेश पूरा हुआ: प्रवेश संख्या {result.AdmissionNumber}, कक्षा {result.Section}। विद्यालय में आपका स्वागत है!", ct);
        await db.SaveChangesAsync(ct);
        return result;
    }

    // ---------------- Summary and export ----------------

    public async Task<AdmissionSummary> SummaryAsync(Guid? sessionId, CancellationToken ct)
    {
        access.EnsureManage();
        var s = await settings.GetAsync(ct);
        var session = sessionId is { } sid ? await db.AcademicSessions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == sid, ct) ?? throw new NotFoundException("Session")
            : await settings.TargetSessionAsync(ct);
        var apps = await db.AdmissionApplications.AsNoTracking().Where(a => a.AcademicSessionId == session.Id)
            .Select(a => new { a.ClassId, a.Status, a.Source, a.SubmittedAt, a.FeeDue, a.FeeWaived, Paid = a.ApplicationFeePaymentId != null, a.InterviewAt }).ToListAsync(ct);
        var appIds = db.AdmissionApplications.Where(a => a.AcademicSessionId == session.Id).Select(a => a.Id);
        var collected = await db.AdmissionFeePayments.Where(p => appIds.Contains(p.AdmissionApplicationId) && p.Status == PaymentStatus.Success).SumAsync(p => (decimal?)p.Amount, ct) ?? 0;
        var today = await calendar.TodayAsync(ct);
        var enquiriesOpen = await db.AdmissionEnquiries.CountAsync(e => e.Status == "New" || e.Status == "Contacted", ct);
        var due = await db.AdmissionEnquiries.CountAsync(e => (e.Status == "New" || e.Status == "Contacted") && e.NextFollowUpOn != null && e.NextFollowUpOn <= today, ct);
        var now = clock.UtcNow;
        var classIds = apps.Select(a => a.ClassId).Concat(s.Classes.Where(c => c.Open).Select(c => c.ClassId)).Distinct().ToList();
        var classes = await db.Classes.AsNoTracking().Where(c => classIds.Contains(c.Id)).OrderBy(c => c.DisplayOrder).Select(c => new { c.Id, c.Name }).ToListAsync(ct);
        var funnel = classes.Select(c =>
        {
            var mine = apps.Where(a => a.ClassId == c.Id).ToList();
            int N(params AdmissionStatus[] st) => mine.Count(a => st.Contains(a.Status));
            var seats = s.Classes.FirstOrDefault(r => r.ClassId == c.Id)?.Seats;
            return new ClassFunnel(c.Id, c.Name, seats, mine.Count, N(AdmissionStatus.Submitted, AdmissionStatus.UnderReview), N(AdmissionStatus.Approved), N(AdmissionStatus.Waitlisted),
                N(AdmissionStatus.Rejected), N(AdmissionStatus.Enrolled), N(AdmissionStatus.Withdrawn), AdmissionMath.SeatsLeft(seats, N(AdmissionStatus.Approved), N(AdmissionStatus.Enrolled)));
        }).ToList();
        var tz = await calendar.TimeZoneAsync(ct);
        var from = today.AddDays(-29);
        var daily = Enumerable.Range(0, 30).Select(i => from.AddDays(i))
            .Select(d => new DayCount(d, apps.Count(a => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(a.SubmittedAt, tz)) == d))).ToList();
        return new AdmissionSummary(session.Id, session.Name, s.PortalOpen, $"{options.PortalBaseUrl.TrimEnd('/')}/apply/{(await core.SchoolCodeAsync(ct)).ToLowerInvariant()}",
            apps.Count, apps.Count(a => a.SubmittedAt > now.AddDays(-7)), apps.Count(a => a.Status is AdmissionStatus.Submitted or AdmissionStatus.UnderReview),
            apps.Count(a => a.Status == AdmissionStatus.Approved), apps.Count(a => a.Status == AdmissionStatus.Waitlisted), apps.Count(a => a.Status == AdmissionStatus.Enrolled),
            apps.Count(a => a.Status == AdmissionStatus.Rejected), apps.Count(a => a.Status == AdmissionStatus.Withdrawn), collected,
            apps.Count(a => a.FeeDue > 0 && !a.FeeWaived && !a.Paid && AdmissionMath.IsOpen(a.Status)), enquiriesOpen, due,
            apps.Count(a => a.InterviewAt > now && AdmissionMath.IsOpen(a.Status)), funnel,
            apps.GroupBy(a => a.Source).Select(g => new SourceCount(g.Key, g.Count())).OrderByDescending(x => x.Count).ToList(), daily);
    }

    public async Task<byte[]> ExportAsync(ApplicationQuery q, CancellationToken ct)
    {
        access.EnsureManage();
        var query = (await FilteredAsync(q, ct)).OrderBy(a => a.ClassId).ThenBy(a => a.ApplicationNumber);
        var rows = await query.Take(5000).ToListAsync(ct);
        var items = await ItemsAsync(rows, ct);
        var tz = await calendar.TimeZoneAsync(ct);
        var byId = rows.ToDictionary(r => r.Id);
        var data = items.Select(i =>
        {
            var a = byId[i.Id];
            var f = AdmissionCoreService.FormOf(a);
            var father = f.Parents.FirstOrDefault(p => p.Relationship == "Father");
            var mother = f.Parents.FirstOrDefault(p => p.Relationship == "Mother");
            return (IReadOnlyList<object?>)[i.ApplicationNumber, TimeZoneInfo.ConvertTimeFromUtc(i.SubmittedAt, tz).ToString("yyyy-MM-dd HH:mm"), i.StudentName,
                i.DateOfBirth.ToString("yyyy-MM-dd"), i.Gender.ToString(), i.ClassName, AdmissionMath.StatusText(i.Status, "en"), i.WaitlistPosition, father?.FullName, father?.Mobile,
                mother?.FullName, mother?.Mobile, a.ApplicantEmail, f.Address, f.City, f.PreviousSchool, f.PreviousClass, i.Source,
                i.FeeDue, i.FeeWaived ? "Waived" : i.FeePaid ? "Paid" : i.FeeDue > 0 ? "Due" : "-", i.Documents, i.DocumentsMissing, i.AgeOk ? "Yes" : "No", i.Sibling ? "Yes" : "No", a.DecisionNotes];
        }).ToList();
        return sheets.Write([new Sheet("Applications",
            ["Application", "Submitted", "Student", "Date of birth", "Gender", "Class", "Status", "Waitlist", "Father", "Father mobile", "Mother", "Mother mobile", "Email",
             "Address", "City", "Previous school", "Previous class", "Source", "Fee", "Fee status", "Documents", "Required missing", "Age fits", "Sibling", "Decision note"], data)]);
    }
}
