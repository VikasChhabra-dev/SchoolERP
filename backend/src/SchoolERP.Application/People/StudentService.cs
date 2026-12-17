using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Application.Configuration;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.People;

/// <summary>
/// Student lifecycle: admission → section/roll → promotion each year → transfer, withdrawal or graduation.
/// Every read goes through StudentAccessService, so parents, students and teachers only see their own scope.
/// </summary>
public sealed class StudentService(
    IAppDbContext db, StudentAccessService access, AcademicSessionService sessions, NumberingService numbering,
    FileService files, ParentService parents, LoginProvisioningService logins, ISecretHasher secrets, ICurrentTenant tenant, IClock clock,
    Fees.SettlementService feeClearance, Library.CirculationService libraryClearance)
{
    // ---------------- Queries ----------------

    public async Task<PagedResult<StudentListItem>> ListAsync(StudentListQuery q, CancellationToken ct)
    {
        var sessionId = q.SessionId ?? await CurrentSessionIdAsync(ct);
        var query = await ScopedStudentsAsync(ct);

        if (q.Status is not null) query = query.Where(s => s.Status == q.Status);
        if (q.SectionId is not null) query = query.Where(s => s.Enrollments.Any(e => e.AcademicSessionId == sessionId && e.SectionId == q.SectionId));
        else if (q.ClassId is not null) query = query.Where(s => s.Enrollments.Any(e => e.AcademicSessionId == sessionId && e.Section.ClassId == q.ClassId));
        else if (q.SessionId is not null) query = query.Where(s => s.Enrollments.Any(e => e.AcademicSessionId == sessionId));
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var term = q.Search.Trim().ToLower();
            query = query.Where(s => (s.FirstName + " " + (s.LastName ?? "")).ToLower().Contains(term) || s.AdmissionNumber.ToLower().Contains(term)
                                     || s.Parents.Any(p => p.Parent.Mobile.Contains(term)));
        }

        var projected = query.Select(s => new
        {
            Student = s,
            Enrollment = s.Enrollments.Where(e => e.AcademicSessionId == sessionId).Select(e => new
            {
                e.SectionId, e.RollNumber, ClassName = e.Section.Class.Name, Order = e.Section.Class.DisplayOrder, SectionName = e.Section.Name
            }).FirstOrDefault(),
            Parent = s.Parents.OrderByDescending(p => p.IsPrimaryContact).Select(p => new { p.Parent.FullName, p.Parent.Mobile }).FirstOrDefault()
        });

        projected = q.Sort switch
        {
            "name" => projected.OrderBy(x => x.Student.FirstName).ThenBy(x => x.Student.LastName),
            "admission" => projected.OrderBy(x => x.Student.AdmissionNumber),
            "-admission" => projected.OrderByDescending(x => x.Student.AdmissionNumber),
            "-admissionDate" => projected.OrderByDescending(x => x.Student.AdmissionDate).ThenByDescending(x => x.Student.AdmissionNumber),
            _ => projected.OrderBy(x => x.Enrollment == null ? 999 : x.Enrollment.Order).ThenBy(x => x.Enrollment!.SectionName)
                          .ThenBy(x => x.Enrollment!.RollNumber).ThenBy(x => x.Student.FirstName)
        };

        var total = await projected.CountAsync(ct);
        var rows = await projected.Skip(q.Skip).Take(q.PageSize).ToListAsync(ct);
        var items = rows.Select(r => new StudentListItem(r.Student.Id, r.Student.AdmissionNumber, FullName(r.Student), r.Student.Gender,
            r.Student.DateOfBirth, r.Enrollment?.SectionId, r.Enrollment?.ClassName, r.Enrollment?.SectionName, r.Enrollment?.RollNumber,
            r.Student.Status, r.Parent?.FullName, r.Parent?.Mobile, ParseId(r.Student.PhotoFileId), r.Student.UserId != null)).ToList();
        return new PagedResult<StudentListItem>(items, q.Page, q.PageSize, total);
    }

    public async Task<StudentDetail> GetAsync(Guid id, CancellationToken ct)
    {
        await access.EnsureCanAccessStudentAsync(id, ct);
        var s = await db.Students.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Student");

        var history = await db.StudentEnrollments.AsNoTracking().Where(e => e.StudentId == id)
            .OrderByDescending(e => e.AcademicSession.StartDate)
            .Select(e => new EnrollmentItem(e.Id, e.AcademicSessionId, e.AcademicSession.Name, e.SectionId, e.Section.Class.Name,
                e.Section.Name, e.RollNumber, e.EnrolledOn, e.LeftOn, e.IsCurrent)).ToListAsync(ct);

        var parentLinks = await db.ParentStudentMappings.AsNoTracking().Where(m => m.StudentId == id)
            .OrderByDescending(m => m.IsPrimaryContact)
            .Select(m => new ParentLink(m.ParentId, m.Parent.FullName, m.Parent.Mobile, m.Parent.Email, m.Relationship,
                m.IsPrimaryContact, m.CanPayFees, m.Parent.UserId != null)).ToListAsync(ct);

        var docs = await (from d in db.StudentDocuments.AsNoTracking()
                          join f in db.FileAttachments on d.FileAttachmentId equals f.Id
                          where d.StudentId == id
                          orderby d.CreatedAt descending
                          select new DocumentItem(d.Id, d.DocumentType, f.Id, f.FileName, f.SizeBytes, f.ContentType, d.IsVerified, d.CreatedAt)).ToListAsync(ct);

        var current = history.FirstOrDefault(h => h.IsCurrent);
        return new StudentDetail(s.Id, s.AdmissionNumber, s.AdmissionDate, s.FirstName, s.LastName, FullName(s), s.DateOfBirth, s.Gender,
            s.BloodGroup, s.Address, s.PreviousSchool, s.PenNumber, s.Status, s.WithdrawnOn, s.WithdrawalReason,
            s.TransferCertificateNumber, s.TransferredToSchool, ParseId(s.PhotoFileId), s.UserId != null, current, parentLinks, docs, history);
    }

    // ---------------- Admission ----------------

    public async Task<AdmitStudentResult> AdmitAsync(AdmitStudentRequest req, CancellationToken ct)
    {
        var (section, session) = await SectionForAdmissionAsync(req.SectionId, ct);
        if (req.AdmissionDate > session.EndDate) throw new BusinessRuleException($"Admission date is after session {session.Name} ends.");
        await EnsureCapacityAsync(section, 1, ct);
        if (req.RollNumber is not null) await EnsureRollFreeAsync(section.Id, req.RollNumber.Value, null, ct);

        string admissionNumber;
        if (!string.IsNullOrWhiteSpace(req.AdmissionNumber))
        {
            admissionNumber = req.AdmissionNumber.Trim().ToUpperInvariant();
            await EnsureAdmissionNumberFreeAsync(admissionNumber, null, ct);
        }
        else admissionNumber = (await numbering.NextAsync(NumberKind.Admission, session.StartDate.Year, 1, ct))[0];

        // Resolve parents before adding anything (lookups must not see half-built state).
        var resolved = await parents.ResolveForAdmissionAsync(req.Parents, ct);

        var student = new Student
        {
            AdmissionNumber = admissionNumber, AdmissionDate = req.AdmissionDate, FirstName = req.FirstName.Trim(), LastName = Blank(req.LastName),
            DateOfBirth = req.DateOfBirth, Gender = req.Gender, BloodGroup = Blank(req.BloodGroup), Address = Blank(req.Address),
            PreviousSchool = Blank(req.PreviousSchool), PenNumber = Blank(req.PenNumber), BranchId = null
        };
        db.Students.Add(student);
        db.StudentEnrollments.Add(new StudentEnrollment
        {
            StudentId = student.Id, AcademicSessionId = session.Id, SectionId = section.Id, RollNumber = req.RollNumber,
            EnrolledOn = req.AdmissionDate < session.StartDate ? session.StartDate : req.AdmissionDate, IsCurrent = true
        });
        parents.AddLinks(student.Id, resolved);
        await db.SaveChangesAsync(ct);

        return new AdmitStudentResult(await GetAsync(student.Id, ct), resolved.Count(r => r.Created), resolved.Count(r => !r.Created));
    }

    public async Task<StudentDetail> UpdateAsync(Guid id, UpdateStudentRequest req, CancellationToken ct)
    {
        var s = await EditableStudentAsync(id, ct);
        var number = req.AdmissionNumber.Trim().ToUpperInvariant();
        if (number != s.AdmissionNumber) await EnsureAdmissionNumberFreeAsync(number, id, ct);
        s.AdmissionNumber = number; s.FirstName = req.FirstName.Trim(); s.LastName = Blank(req.LastName); s.DateOfBirth = req.DateOfBirth;
        s.Gender = req.Gender; s.BloodGroup = Blank(req.BloodGroup); s.Address = Blank(req.Address); s.PreviousSchool = Blank(req.PreviousSchool);
        s.PenNumber = Blank(req.PenNumber); s.AdmissionDate = req.AdmissionDate;
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    public async Task<StudentDetail> ChangeSectionAsync(Guid id, ChangeSectionRequest req, CancellationToken ct)
    {
        var s = await EditableStudentAsync(id, ct);
        if (s.Status != StudentStatus.Active) throw new BusinessRuleException("Only active students can change section.");
        var enrollment = await CurrentEnrollmentAsync(id, ct) ?? throw new BusinessRuleException("The student has no current enrollment.");
        var target = await db.Sections.FirstOrDefaultAsync(x => x.Id == req.SectionId, ct) ?? throw new NotFoundException("Section");
        if (target.AcademicSessionId != enrollment.AcademicSessionId)
            throw new BusinessRuleException("The new section must be in the same session. Use promotion to move between sessions.");
        await sessions.EditableAsync(target.AcademicSessionId, ct);
        if (target.Id != enrollment.SectionId) await EnsureCapacityAsync(target, 1, ct);
        if (req.RollNumber is not null) await EnsureRollFreeAsync(target.Id, req.RollNumber.Value, enrollment.Id, ct);

        enrollment.SectionId = target.Id;
        enrollment.RollNumber = req.RollNumber;
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    /// <summary>Numbers every active student of a section 1..n in the chosen order.</summary>
    public async Task<RollNumberResult> GenerateRollNumbersAsync(Guid sectionId, RollNumberRequest req, CancellationToken ct)
    {
        var section = await db.Sections.FirstOrDefaultAsync(x => x.Id == sectionId, ct) ?? throw new NotFoundException("Section");
        await sessions.EditableAsync(section.AcademicSessionId, ct);
        var rows = await db.StudentEnrollments.Where(e => e.SectionId == sectionId && e.IsCurrent)
            .Select(e => new { Enrollment = e, e.Student.FirstName, e.Student.LastName, e.Student.AdmissionNumber, e.Student.Gender }).ToListAsync(ct);

        var ordered = req.Order switch
        {
            "admission" => rows.OrderBy(r => r.AdmissionNumber, StringComparer.Ordinal),
            "gender-name" => rows.OrderBy(r => r.Gender == Gender.Female ? 0 : 1).ThenBy(r => r.FirstName).ThenBy(r => r.LastName),
            _ => rows.OrderBy(r => r.FirstName).ThenBy(r => r.LastName).ThenBy(r => r.AdmissionNumber)
        };

        // Clear first, then assign: the (section, roll) unique index would otherwise trip on swaps.
        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            foreach (var r in rows) r.Enrollment.RollNumber = null;
            await db.SaveChangesAsync(ct);
            var n = 1;
            foreach (var r in ordered) r.Enrollment.RollNumber = n++;
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        });
        return new RollNumberResult(rows.Count);
    }

    // ---------------- Leaving ----------------

    public async Task<StudentDetail> TransferAsync(Guid id, TransferStudentRequest req, CancellationToken ct)
    {
        if (req.IssueTransferCertificate)
        {
            await feeClearance.EnsureClearedForTcAsync(id, req.LeavingDate, ct);
            await libraryClearance.EnsureClearedForTcAsync(id, ct);
        }
        var s = await LeaveAsync(id, req.LeavingDate, StudentStatus.Transferred, req.Reason, ct);
        s.TransferredToSchool = Blank(req.TransferredToSchool);
        if (req.IssueTransferCertificate && s.TransferCertificateNumber is null)
            s.TransferCertificateNumber = (await numbering.NextAsync(NumberKind.TransferCertificate, req.LeavingDate.Year, 1, ct))[0];
        await db.SaveChangesAsync(ct);
        await logins.DeactivateAsync(s.UserId, ct);
        return await GetAsync(id, ct);
    }

    public async Task<StudentDetail> WithdrawAsync(Guid id, WithdrawStudentRequest req, CancellationToken ct)
    {
        var s = await LeaveAsync(id, req.LeavingDate, StudentStatus.Withdrawn, req.Reason, ct);
        await db.SaveChangesAsync(ct);
        await logins.DeactivateAsync(s.UserId, ct);
        return await GetAsync(id, ct);
    }

    private async Task<Student> LeaveAsync(Guid id, DateOnly date, StudentStatus status, string reason, CancellationToken ct)
    {
        var s = await EditableStudentAsync(id, ct);
        if (s.Status != StudentStatus.Active) throw new BusinessRuleException($"This student is already {s.Status.ToString().ToLowerInvariant()}.");
        if (date < s.AdmissionDate) throw new BusinessRuleException("Leaving date cannot be before the admission date.");
        if (date > DateOnly.FromDateTime(clock.UtcNow).AddDays(60)) throw new BusinessRuleException("Leaving date is too far in the future.");

        foreach (var e in await db.StudentEnrollments.Where(e => e.StudentId == id && e.IsCurrent).ToListAsync(ct))
        {
            e.IsCurrent = false;
            e.LeftOn = date;
        }
        // Transport ends on the leaving date (dues after it are cancelled in the leaving settlement).
        foreach (var m in await db.StudentTransportMappings.Where(m => m.StudentId == id && (m.ToDate == null || m.ToDate > date)).ToListAsync(ct))
        {
            if (m.FromDate > date) db.StudentTransportMappings.Remove(m); else m.ToDate = date;
        }
        s.Status = status;
        s.WithdrawnOn = date;
        s.WithdrawalReason = reason.Trim();
        return s;
        // Fee settlement for leavers: Fees → student account → Leaving settlement (SettlementService). A TC needs fee clearance if the school requires it.
    }

    // ---------------- Promotion ----------------

    public async Task<PromoteResult> PromoteAsync(PromoteRequest req, CancellationToken ct)
    {
        var from = await db.Sections.Include(s => s.Class).Include(s => s.AcademicSession).FirstOrDefaultAsync(s => s.Id == req.FromSectionId, ct)
                   ?? throw new NotFoundException("Section");
        var target = await sessions.EditableAsync(req.ToSessionId, ct);
        if (target.StartDate <= from.AcademicSession.StartDate) throw new BusinessRuleException("Students can only be promoted into a later session.");

        var ids = req.Items.Select(i => i.StudentId).ToList();
        var enrollments = await db.StudentEnrollments.Include(e => e.Student)
            .Where(e => e.SectionId == from.Id && e.IsCurrent && ids.Contains(e.StudentId)).ToListAsync(ct);
        var missing = ids.Except(enrollments.Select(e => e.StudentId)).Count();
        if (missing > 0) throw new BusinessRuleException($"{missing} of the selected students are not current in {from.Class.Name} {from.Name}.");
        if (await db.StudentEnrollments.AnyAsync(e => ids.Contains(e.StudentId) && e.AcademicSessionId == target.Id, ct))
            throw new BusinessRuleException($"Some selected students already have a place in {target.Name}.");

        var targetIds = req.Items.Where(i => i.ToSectionId is not null).Select(i => i.ToSectionId!.Value).Distinct().ToList();
        var targets = await db.Sections.Include(s => s.Class).Where(s => targetIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
        foreach (var t in targetIds)
        {
            if (!targets.TryGetValue(t, out var sec) || sec.AcademicSessionId != target.Id)
                throw new BusinessRuleException($"Target sections must belong to session {target.Name}.");
            await EnsureCapacityAsync(sec, req.Items.Count(i => i.ToSectionId == t), ct);
        }

        int promoted = 0, detained = 0, graduated = 0;
        foreach (var item in req.Items)
        {
            var e = enrollments.Single(x => x.StudentId == item.StudentId);
            if (e.Student.Status != StudentStatus.Active) throw new BusinessRuleException($"{FullName(e.Student)} is not active.");
            e.IsCurrent = false;
            e.LeftOn = from.AcademicSession.EndDate;

            if (item.Action == PromotionAction.Graduate)
            {
                e.Student.Status = StudentStatus.Alumni;
                e.Student.WithdrawnOn = from.AcademicSession.EndDate;
                graduated++;
                continue;
            }
            var to = targets[item.ToSectionId!.Value];
            if (item.Action == PromotionAction.Promote && to.Class.DisplayOrder <= from.Class.DisplayOrder)
                throw new BusinessRuleException($"{FullName(e.Student)}: promotion must go to a higher class than {from.Class.Name}.");
            if (item.Action == PromotionAction.Detain && to.ClassId != from.ClassId)
                throw new BusinessRuleException($"{FullName(e.Student)}: a detained student stays in {from.Class.Name}.");

            db.StudentEnrollments.Add(new StudentEnrollment
            {
                StudentId = e.StudentId, AcademicSessionId = target.Id, SectionId = to.Id, EnrolledOn = target.StartDate, IsCurrent = true
            });
            if (item.Action == PromotionAction.Promote) promoted++; else detained++;
        }
        await db.SaveChangesAsync(ct);
        return new PromoteResult(promoted, detained, graduated);
    }

    // ---------------- Photo, documents ----------------

    public async Task<StudentDetail> SetPhotoAsync(Guid id, Stream content, string fileName, string contentType, long length, CancellationToken ct)
    {
        var s = await EditableStudentAsync(id, ct);
        var file = await files.UploadImageAsync(content, fileName, contentType, length, "StudentPhoto", s.Id, ct);
        var old = ParseId(s.PhotoFileId);
        s.PhotoFileId = file.Id.ToString();
        await db.SaveChangesAsync(ct);
        if (old is not null) await files.DeleteAsync(old.Value, ct);
        return await GetAsync(id, ct);
    }

    public async Task<DocumentItem> AddDocumentAsync(Guid id, string documentType, Stream content, string fileName, string contentType, long length, CancellationToken ct)
    {
        var s = await EditableStudentAsync(id, ct);
        if (!Validation.StudentDocumentTypes.Contains(documentType)) throw new BusinessRuleException("Choose a document type from the list.");
        if (await db.StudentDocuments.CountAsync(d => d.StudentId == id, ct) >= 30) throw new BusinessRuleException("A student can have at most 30 documents.");
        var file = await files.UploadDocumentAsync(content, fileName, contentType, length, "StudentDocument", s.Id, ct);
        var doc = new StudentDocument { StudentId = id, DocumentType = documentType, FileAttachmentId = file.Id };
        db.StudentDocuments.Add(doc);
        await db.SaveChangesAsync(ct);
        return new DocumentItem(doc.Id, doc.DocumentType, file.Id, file.FileName, file.SizeBytes, file.ContentType, false, doc.CreatedAt);
    }

    public async Task SetDocumentVerifiedAsync(Guid id, Guid documentId, bool verified, CancellationToken ct)
    {
        await EditableStudentAsync(id, ct);
        var doc = await db.StudentDocuments.FirstOrDefaultAsync(d => d.Id == documentId && d.StudentId == id, ct) ?? throw new NotFoundException("Document");
        doc.IsVerified = verified;
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteDocumentAsync(Guid id, Guid documentId, CancellationToken ct)
    {
        await EditableStudentAsync(id, ct);
        var doc = await db.StudentDocuments.FirstOrDefaultAsync(d => d.Id == documentId && d.StudentId == id, ct) ?? throw new NotFoundException("Document");
        db.StudentDocuments.Remove(doc);
        await db.SaveChangesAsync(ct);
        await files.DeleteAsync(doc.FileAttachmentId, ct);
    }

    // ---------------- Login ----------------

    /// <summary>Students sign in with their admission number. Without their own email/mobile an initial password is required.</summary>
    public async Task<CreateLoginResult> CreateLoginAsync(Guid id, CreateLoginRequest req, CancellationToken ct)
    {
        var s = await EditableStudentAsync(id, ct);
        if (s.Status != StudentStatus.Active) throw new BusinessRuleException("Only active students can get a login.");
        if (s.UserId is not null) throw new ConflictException("This student already has a login.");
        if (string.IsNullOrEmpty(req.InitialPassword)) throw new BusinessRuleException("Set an initial password for the student (they sign in with their admission number).");
        var userId = await logins.CreateAsync(SystemRole.Student, FullName(s), null, null, req.InitialPassword, null, ct);
        s.UserId = userId;
        await db.SaveChangesAsync(ct);
        return new CreateLoginResult(userId, s.AdmissionNumber, false);
    }

    // ---------------- ID card ----------------

    public async Task<IdCard> IdCardAsync(Guid id, CancellationToken ct)
    {
        var d = await GetAsync(id, ct);
        if (d.Status != StudentStatus.Active) throw new BusinessRuleException("ID cards are only issued to active students.");
        var school = await db.Schools.AsNoTracking().FirstAsync(s => s.Id == tenant.SchoolId, ct);
        var session = d.Current is null ? null : await db.AcademicSessions.AsNoTracking().FirstOrDefaultAsync(s => s.Id == d.Current.SessionId, ct);
        var parent = d.Parents.FirstOrDefault();
        return new IdCard(school.Name, ParseId(school.LogoFileId), $"{school.AddressLine1}, {school.City}, {school.State} {school.PostalCode}", school.Phone,
            d.Id, d.FullName, d.AdmissionNumber, d.Current?.ClassName, d.Current?.SectionName, d.Current?.RollNumber, d.DateOfBirth, d.BloodGroup,
            d.PhotoFileId, parent?.FullName, parent?.Mobile, session?.Name, session?.EndDate, CardToken(d.Id));
    }

    /// <summary>Scanning a card at the gate or library: the QR is HMAC-signed so a printed fake doesn't verify.</summary>
    public async Task<CardVerification> VerifyCardAsync(string token, CancellationToken ct)
    {
        var parts = token.Split('.');
        if (parts.Length != 3 || parts[0] != "SERP1" || !Guid.TryParseExact(parts[1], "N", out var id) || CardToken(id) != token)
            return new CardVerification(false, null, null, null, null, null, null);
        var s = await db.Students.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (s is null) return new CardVerification(false, null, null, null, null, null, null);
        var e = await db.StudentEnrollments.AsNoTracking().Where(x => x.StudentId == id && x.IsCurrent)
            .OrderByDescending(x => x.AcademicSession.StartDate).Select(x => new { ClassName = x.Section.Class.Name, SectionName = x.Section.Name }).FirstOrDefaultAsync(ct);
        return new CardVerification(s.Status == StudentStatus.Active, FullName(s), s.AdmissionNumber, e?.ClassName, e?.SectionName, s.Status, ParseId(s.PhotoFileId));
    }

    private string CardToken(Guid id) => $"SERP1.{id:N}.{secrets.Hash($"idcard:{tenant.SchoolId}:{id}")[..20]}";

    // ---------------- helpers (shared with import) ----------------

    internal async Task<IQueryable<Student>> ScopedStudentsAsync(CancellationToken ct)
    {
        var scope = await access.GetScopeAsync(ct);
        var q = db.Students.AsNoTracking();
        if (!scope.AllInSchool)
        {
            var ids = scope.StudentIds.ToList();
            q = q.Where(s => ids.Contains(s.Id));
        }
        return q;
    }

    internal async Task<(Section section, AcademicSession session)> SectionForAdmissionAsync(Guid sectionId, CancellationToken ct)
    {
        var section = await db.Sections.FirstOrDefaultAsync(s => s.Id == sectionId, ct) ?? throw new NotFoundException("Section");
        var session = await sessions.EditableAsync(section.AcademicSessionId, ct);
        return (section, session);
    }

    internal async Task EnsureCapacityAsync(Section section, int adding, CancellationToken ct)
    {
        var enrolled = await db.StudentEnrollments.CountAsync(e => e.SectionId == section.Id && e.IsCurrent, ct);
        if (enrolled + adding > section.Capacity)
            throw new BusinessRuleException($"Section {section.Name} is full ({enrolled}/{section.Capacity}). Increase its capacity or choose another section.");
    }

    internal async Task EnsureAdmissionNumberFreeAsync(string number, Guid? selfId, CancellationToken ct)
    {
        var school = tenant.SchoolId;
        if (await db.Students.IgnoreQueryFilters().AnyAsync(s => s.SchoolId == school && s.AdmissionNumber == number && s.Id != selfId, ct))
            throw new ConflictException($"Admission number {number} is already used.");
    }

    private async Task EnsureRollFreeAsync(Guid sectionId, int roll, Guid? selfEnrollmentId, CancellationToken ct)
    {
        if (await db.StudentEnrollments.AnyAsync(e => e.SectionId == sectionId && e.RollNumber == roll && e.Id != selfEnrollmentId, ct))
            throw new ConflictException($"Roll number {roll} is already taken in this section.");
    }

    private async Task<Student> EditableStudentAsync(Guid id, CancellationToken ct)
    {
        await access.EnsureCanAccessStudentAsync(id, ct);
        return await db.Students.FirstOrDefaultAsync(s => s.Id == id, ct) ?? throw new NotFoundException("Student");
    }

    private Task<StudentEnrollment?> CurrentEnrollmentAsync(Guid id, CancellationToken ct) =>
        db.StudentEnrollments.Where(e => e.StudentId == id && e.IsCurrent).OrderByDescending(e => e.AcademicSession.StartDate).FirstOrDefaultAsync(ct);

    private async Task<Guid?> CurrentSessionIdAsync(CancellationToken ct) =>
        await db.AcademicSessions.Where(s => s.IsCurrent).Select(s => (Guid?)s.Id).FirstOrDefaultAsync(ct);

    internal static string FullName(Student s) => string.IsNullOrWhiteSpace(s.LastName) ? s.FirstName : $"{s.FirstName} {s.LastName}";
    private static string? Blank(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
    internal static Guid? ParseId(string? v) => Guid.TryParse(v, out var g) ? g : null;
}
