using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Application.Configuration;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.People;

/// <summary>Teachers and non-teaching staff (separate tables, one service), plus teaching assignments.</summary>
public sealed class EmployeeService(IAppDbContext db, NumberingService numbering, FileService files, LoginProvisioningService logins,
    AcademicSessionService sessions, StudentAccessService access, IClock clock)
{
    // ---------------- Queries ----------------

    public async Task<PagedResult<EmployeeListItem>> ListAsync(EmployeeListQuery q, CancellationToken ct)
    {
        // Filter each table in SQL, merge in memory: a school has at most a few hundred employees.
        var current = await CurrentSessionIdAsync(ct);
        var term = string.IsNullOrWhiteSpace(q.Search) ? null : q.Search.Trim().ToLower();
        var rows = new List<Row>();

        if (q.Type is null or EmployeeType.Teacher)
        {
            var t = db.Teachers.AsNoTracking();
            if (q.IsActive is not null) t = t.Where(x => x.IsActive == q.IsActive);
            if (term is not null) t = t.Where(x => x.FullName.ToLower().Contains(term) || x.EmployeeCode.ToLower().Contains(term) || x.Mobile.Contains(term));
            rows.AddRange((await t.Select(x => new
            {
                x.Id, x.EmployeeCode, x.FullName, x.Designation, x.Mobile, x.Email, x.IsActive, HasLogin = x.UserId != null, x.PhotoFileId,
                Assignments = db.TeacherAssignments.Count(a => a.TeacherId == x.Id && a.AcademicSessionId == current),
                ClassOf = db.Sections.Where(s => s.ClassTeacherId == x.Id && s.AcademicSessionId == current).Select(s => s.Class.Name + " " + s.Name).FirstOrDefault()
            }).ToListAsync(ct)).Select(x => new Row(x.Id, EmployeeType.Teacher, x.EmployeeCode, x.FullName, x.Designation, x.Mobile, x.Email,
                x.IsActive, x.HasLogin, x.PhotoFileId, x.Assignments, x.ClassOf)));
        }
        if (q.Type is null or EmployeeType.Staff)
        {
            var t = db.Staff.AsNoTracking();
            if (q.IsActive is not null) t = t.Where(x => x.IsActive == q.IsActive);
            if (term is not null) t = t.Where(x => x.FullName.ToLower().Contains(term) || x.EmployeeCode.ToLower().Contains(term) || x.Mobile.Contains(term));
            rows.AddRange((await t.Select(x => new { x.Id, x.EmployeeCode, x.FullName, x.Designation, x.Mobile, x.Email, x.IsActive, HasLogin = x.UserId != null, x.PhotoFileId })
                .ToListAsync(ct)).Select(x => new Row(x.Id, EmployeeType.Staff, x.EmployeeCode, x.FullName, x.Designation, x.Mobile, x.Email,
                x.IsActive, x.HasLogin, x.PhotoFileId, 0, null)));
        }

        var page = rows.OrderBy(r => r.FullName, StringComparer.OrdinalIgnoreCase).Skip(q.Skip).Take(q.PageSize)
            .Select(r => new EmployeeListItem(r.Id, r.Type, r.EmployeeCode, r.FullName, r.Designation, r.Mobile, r.Email, r.IsActive, r.HasLogin,
                StudentService.ParseId(r.PhotoFileId), r.Assignments, r.ClassTeacherOf)).ToList();
        return new PagedResult<EmployeeListItem>(page, q.Page, q.PageSize, rows.Count);
    }

    private sealed record Row(Guid Id, EmployeeType Type, string EmployeeCode, string FullName, string? Designation, string Mobile, string? Email,
        bool IsActive, bool HasLogin, string? PhotoFileId, int Assignments, string? ClassTeacherOf);

    public async Task<EmployeeDetail> GetAsync(EmployeeType type, Guid id, CancellationToken ct)
    {
        var e = await FindAsync(type, id, ct, tracking: false);
        var current = await CurrentSessionIdAsync(ct);
        var assignments = type == EmployeeType.Teacher ? await AssignmentQuery(a => a.TeacherId == id && a.AcademicSessionId == current).ToListAsync(ct) : [];
        var classTeacherOf = type == EmployeeType.Teacher
            ? await db.Sections.AsNoTracking().Where(s => s.ClassTeacherId == id).OrderByDescending(s => s.AcademicSession.StartDate)
                .Select(s => new SectionRef(s.Id, s.Class.Name, s.Name, s.AcademicSession.Name)).ToListAsync(ct)
            : [];
        var docs = access.CanSeeEmployeeDocuments
            ? await (from d in db.EmployeeDocuments.AsNoTracking()
                     join f in db.FileAttachments on d.FileAttachmentId equals f.Id
                     where d.EmployeeId == id && d.EmployeeType == type
                     orderby d.CreatedAt descending
                     select new DocumentItem(d.Id, d.DocumentType, f.Id, f.FileName, f.SizeBytes, f.ContentType, false, d.CreatedAt)).ToListAsync(ct)
            : [];
        return new EmployeeDetail(e.Id, type, e.EmployeeCode, e.FullName, e.Gender, e.DateOfBirth, e.Mobile, e.Email, e.JoiningDate, e.RelievingDate,
            e.Designation, e.Qualification, e is Teacher t ? t.Specialization : ((Staff)e).Department, e.BranchId, e.IsActive, e.UserId != null,
            StudentService.ParseId(e.PhotoFileId), assignments, classTeacherOf, docs);
    }

    // ---------------- Commands ----------------

    public async Task<EmployeeDetail> CreateAsync(EmployeeType type, SaveEmployeeRequest req, CancellationToken ct)
    {
        var mobile = Identifiers.NormalizeMobile(req.Mobile)!;
        string code;
        if (!string.IsNullOrWhiteSpace(req.EmployeeCode))
        {
            code = req.EmployeeCode.Trim().ToUpperInvariant();
            await EnsureCodeFreeAsync(code, null, ct);
        }
        else code = (await numbering.NextAsync(NumberKind.Employee, req.JoiningDate.Year, 1, ct))[0];
        await EnsureMobileFreeAsync(mobile, null, ct);
        await ValidateBranchAsync(req.BranchId, ct);

        Employee e = type == EmployeeType.Teacher ? new Teacher() : new Staff();
        e.EmployeeCode = code;
        Apply(e, req, mobile);
        if (e is Teacher t) db.Teachers.Add(t); else db.Staff.Add((Staff)e);
        await db.SaveChangesAsync(ct);
        return await GetAsync(type, e.Id, ct);
    }

    public async Task<EmployeeDetail> UpdateAsync(EmployeeType type, Guid id, SaveEmployeeRequest req, CancellationToken ct)
    {
        var e = await FindAsync(type, id, ct);
        var mobile = Identifiers.NormalizeMobile(req.Mobile)!;
        var code = string.IsNullOrWhiteSpace(req.EmployeeCode) ? e.EmployeeCode : req.EmployeeCode.Trim().ToUpperInvariant();
        if (code != e.EmployeeCode) await EnsureCodeFreeAsync(code, id, ct);
        if (mobile != e.Mobile) await EnsureMobileFreeAsync(mobile, id, ct);
        await ValidateBranchAsync(req.BranchId, ct);
        e.EmployeeCode = code;
        Apply(e, req, mobile);
        await db.SaveChangesAsync(ct);
        return await GetAsync(type, id, ct);
    }

    /// <summary>Marks the employee as relieved, ends this session's teaching assignments and disables the login.</summary>
    public async Task<EmployeeDetail> RelieveAsync(EmployeeType type, Guid id, RelieveEmployeeRequest req, CancellationToken ct)
    {
        var e = await FindAsync(type, id, ct);
        if (!e.IsActive) throw new BusinessRuleException("Already relieved.");
        if (req.RelievingDate < e.JoiningDate) throw new BusinessRuleException("Relieving date cannot be before the joining date.");
        if (type == EmployeeType.Teacher)
        {
            var current = await CurrentSessionIdAsync(ct);
            var classOf = await db.Sections.Where(s => s.ClassTeacherId == id && s.AcademicSessionId == current)
                .Select(s => s.Class.Name + " " + s.Name).FirstOrDefaultAsync(ct);
            if (classOf is not null) throw new BusinessRuleException($"Assign a new class teacher for {classOf} first.");
            db.TeacherAssignments.RemoveRange(await db.TeacherAssignments.Where(a => a.TeacherId == id && a.AcademicSessionId == current).ToListAsync(ct));
        }
        e.IsActive = false;
        e.RelievingDate = req.RelievingDate;
        await db.SaveChangesAsync(ct);
        await logins.DeactivateAsync(e.UserId, ct);
        return await GetAsync(type, id, ct);
    }

    public async Task<EmployeeDetail> RejoinAsync(EmployeeType type, Guid id, CancellationToken ct)
    {
        var e = await FindAsync(type, id, ct);
        e.IsActive = true;
        e.RelievingDate = null;
        await db.SaveChangesAsync(ct);
        return await GetAsync(type, id, ct);
    }

    public async Task<EmployeeDetail> SetPhotoAsync(EmployeeType type, Guid id, Stream content, string fileName, string contentType, long length, CancellationToken ct)
    {
        var e = await FindAsync(type, id, ct);
        var file = await files.UploadImageAsync(content, fileName, contentType, length, "EmployeePhoto", id, ct);
        var old = StudentService.ParseId(e.PhotoFileId);
        e.PhotoFileId = file.Id.ToString();
        await db.SaveChangesAsync(ct);
        if (old is not null) await files.DeleteAsync(old.Value, ct);
        return await GetAsync(type, id, ct);
    }

    public async Task<DocumentItem> AddDocumentAsync(EmployeeType type, Guid id, string documentType, Stream content, string fileName,
        string contentType, long length, CancellationToken ct)
    {
        await FindAsync(type, id, ct);
        if (!Validation.EmployeeDocumentTypes.Contains(documentType)) throw new BusinessRuleException("Choose a document type from the list.");
        var file = await files.UploadDocumentAsync(content, fileName, contentType, length, "EmployeeDocument", id, ct);
        var doc = new EmployeeDocument { EmployeeId = id, EmployeeType = type, DocumentType = documentType, FileAttachmentId = file.Id };
        db.EmployeeDocuments.Add(doc);
        await db.SaveChangesAsync(ct);
        return new DocumentItem(doc.Id, doc.DocumentType, file.Id, file.FileName, file.SizeBytes, file.ContentType, false, doc.CreatedAt);
    }

    public async Task DeleteDocumentAsync(EmployeeType type, Guid id, Guid documentId, CancellationToken ct)
    {
        var doc = await db.EmployeeDocuments.FirstOrDefaultAsync(d => d.Id == documentId && d.EmployeeId == id && d.EmployeeType == type, ct)
                  ?? throw new NotFoundException("Document");
        db.EmployeeDocuments.Remove(doc);
        await db.SaveChangesAsync(ct);
        await files.DeleteAsync(doc.FileAttachmentId, ct);
    }

    /// <summary>Teachers get the Teacher role; staff need a role chosen by the admin (e.g. Cashier, Librarian).</summary>
    public async Task<CreateLoginResult> CreateLoginAsync(EmployeeType type, Guid id, CreateLoginRequest req, CancellationToken ct)
    {
        var e = await FindAsync(type, id, ct);
        if (!e.IsActive) throw new BusinessRuleException("Relieved employees cannot get a login.");
        if (e.UserId is not null) throw new ConflictException("This employee already has a login.");
        if (type == EmployeeType.Staff && req.RoleId is null) throw new BusinessRuleException("Choose a role for this staff member.");
        var userId = await logins.CreateAsync(type == EmployeeType.Teacher ? SystemRole.Teacher : null, e.FullName, e.Email, e.Mobile,
            req.InitialPassword, req.RoleId, ct);
        e.UserId = userId;
        await db.SaveChangesAsync(ct);
        return new CreateLoginResult(userId, e.Mobile, string.IsNullOrEmpty(req.InitialPassword));
    }

    // ---------------- Teaching assignments ----------------

    public async Task<IReadOnlyList<AssignmentItem>> ListAssignmentsAsync(Guid? sessionId, Guid? sectionId, Guid? teacherId, CancellationToken ct)
    {
        var sid = sessionId ?? await CurrentSessionIdAsync(ct);
        return await AssignmentQuery(a => a.AcademicSessionId == sid && (sectionId == null || a.SectionId == sectionId) && (teacherId == null || a.TeacherId == teacherId))
            .ToListAsync(ct);
    }

    public async Task<AssignmentItem> CreateAssignmentAsync(CreateAssignmentRequest req, CancellationToken ct)
    {
        var section = await db.Sections.FirstOrDefaultAsync(s => s.Id == req.SectionId, ct) ?? throw new NotFoundException("Section");
        await sessions.EditableAsync(section.AcademicSessionId, ct);
        if (!await db.Teachers.AnyAsync(t => t.Id == req.TeacherId && t.IsActive, ct)) throw new BusinessRuleException("Teacher not found or relieved.");
        if (!await db.ClassSubjects.AnyAsync(cs => cs.ClassId == section.ClassId && cs.SubjectId == req.SubjectId && cs.AcademicSessionId == section.AcademicSessionId, ct))
            throw new BusinessRuleException("This subject isn't taught in this class this session. Add it on the Classes page first.");
        var taken = await db.TeacherAssignments.Where(a => a.SectionId == req.SectionId && a.SubjectId == req.SubjectId)
            .Select(a => a.Teacher.FullName).FirstOrDefaultAsync(ct);
        if (taken is not null) throw new ConflictException($"{taken} already teaches this subject in this section.");

        var a = new TeacherAssignment { TeacherId = req.TeacherId, SectionId = req.SectionId, SubjectId = req.SubjectId, AcademicSessionId = section.AcademicSessionId };
        db.TeacherAssignments.Add(a);
        await db.SaveChangesAsync(ct);
        return await AssignmentQuery(x => x.Id == a.Id).FirstAsync(ct);
    }

    public async Task DeleteAssignmentAsync(Guid id, CancellationToken ct)
    {
        var a = await db.TeacherAssignments.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Assignment");
        await sessions.EditableAsync(a.AcademicSessionId, ct);
        db.TeacherAssignments.Remove(a);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>One class teacher per section, and a teacher is class teacher of at most one section per session.</summary>
    public async Task SetClassTeacherAsync(Guid sectionId, SetClassTeacherRequest req, CancellationToken ct)
    {
        var section = await db.Sections.FirstOrDefaultAsync(s => s.Id == sectionId, ct) ?? throw new NotFoundException("Section");
        await sessions.EditableAsync(section.AcademicSessionId, ct);
        if (req.TeacherId is { } tid)
        {
            if (!await db.Teachers.AnyAsync(t => t.Id == tid && t.IsActive, ct)) throw new BusinessRuleException("Teacher not found or relieved.");
            var other = await db.Sections.Where(s => s.ClassTeacherId == tid && s.AcademicSessionId == section.AcademicSessionId && s.Id != sectionId)
                .Select(s => s.Class.Name + " " + s.Name).FirstOrDefaultAsync(ct);
            if (other is not null) throw new BusinessRuleException($"This teacher is already class teacher of {other}.");
        }
        section.ClassTeacherId = req.TeacherId;
        await db.SaveChangesAsync(ct);
    }

    // ---------------- helpers ----------------

    private IQueryable<AssignmentItem> AssignmentQuery(System.Linq.Expressions.Expression<Func<TeacherAssignment, bool>> filter) =>
        from a in db.TeacherAssignments.AsNoTracking().Where(filter)
        join cs in db.ClassSubjects on new { a.Section.ClassId, a.SubjectId, a.AcademicSessionId } equals new { cs.ClassId, cs.SubjectId, cs.AcademicSessionId } into csj
        from cs in csj.DefaultIfEmpty()
        orderby a.Section.Class.DisplayOrder, a.Section.Name, a.Subject.Name
        select new AssignmentItem(a.Id, a.TeacherId, a.Teacher.FullName, a.SectionId, a.Section.Class.Name, a.Section.Name, a.SubjectId, a.Subject.Name,
            cs == null ? 0 : cs.PeriodsPerWeek);

    private async Task<Employee> FindAsync(EmployeeType type, Guid id, CancellationToken ct, bool tracking = true)
    {
        Employee? e = type == EmployeeType.Teacher
            ? await (tracking ? db.Teachers : db.Teachers.AsNoTracking()).FirstOrDefaultAsync(x => x.Id == id, ct)
            : await (tracking ? db.Staff : db.Staff.AsNoTracking()).FirstOrDefaultAsync(x => x.Id == id, ct);
        return e ?? throw new NotFoundException(type == EmployeeType.Teacher ? "Teacher" : "Staff member");
    }

    private async Task EnsureCodeFreeAsync(string code, Guid? selfId, CancellationToken ct)
    {
        if (await db.Teachers.AnyAsync(t => t.EmployeeCode == code && t.Id != selfId, ct) || await db.Staff.AnyAsync(t => t.EmployeeCode == code && t.Id != selfId, ct))
            throw new ConflictException($"Employee code {code} is already used.");
    }

    private async Task EnsureMobileFreeAsync(string mobile, Guid? selfId, CancellationToken ct)
    {
        if (await db.Teachers.AnyAsync(t => t.Mobile == mobile && t.Id != selfId, ct) || await db.Staff.AnyAsync(t => t.Mobile == mobile && t.Id != selfId, ct))
            throw new ConflictException("Another employee already uses this mobile number.");
    }

    private async Task ValidateBranchAsync(Guid? branchId, CancellationToken ct)
    {
        if (branchId is not null && !await db.Branches.AnyAsync(b => b.Id == branchId, ct)) throw new BusinessRuleException("Branch not found.");
    }

    private async Task<Guid?> CurrentSessionIdAsync(CancellationToken ct) =>
        await db.AcademicSessions.Where(s => s.IsCurrent).Select(s => (Guid?)s.Id).FirstOrDefaultAsync(ct);

    private static void Apply(Employee e, SaveEmployeeRequest r, string mobile)
    {
        e.FullName = r.FullName.Trim();
        e.Gender = r.Gender;
        e.DateOfBirth = r.DateOfBirth;
        e.Mobile = mobile;
        e.Email = string.IsNullOrWhiteSpace(r.Email) ? null : r.Email.Trim();
        e.JoiningDate = r.JoiningDate;
        e.Designation = string.IsNullOrWhiteSpace(r.Designation) ? null : r.Designation.Trim();
        e.Qualification = string.IsNullOrWhiteSpace(r.Qualification) ? null : r.Qualification.Trim();
        e.BranchId = r.BranchId;
        var extra = string.IsNullOrWhiteSpace(r.SpecializationOrDepartment) ? null : r.SpecializationOrDepartment.Trim();
        if (e is Teacher t) t.Specialization = extra; else ((Staff)e).Department = extra;
    }
}
