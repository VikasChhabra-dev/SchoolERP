using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Domain.Entities;

namespace SchoolERP.Application.Configuration;

// =====================================================================
// Branches
// =====================================================================

public sealed class BranchService(IAppDbContext db)
{
    public async Task<IReadOnlyList<BranchItem>> ListAsync(CancellationToken ct) =>
        await db.Branches.AsNoTracking().OrderByDescending(b => b.IsMain).ThenBy(b => b.Name)
            .Select(b => new BranchItem(b.Id, b.Code, b.Name, b.Address, b.Phone, b.IsMain, b.IsActive)).ToListAsync(ct);

    public async Task<BranchItem> CreateAsync(SaveBranchRequest req, CancellationToken ct)
    {
        var code = req.Code.Trim().ToUpperInvariant();
        await EnsureUniqueAsync(null, code, ct);
        var b = new Branch { Code = code, Name = req.Name.Trim(), Address = req.Address, Phone = req.Phone, IsActive = req.IsActive };
        db.Branches.Add(b);
        await db.SaveChangesAsync(ct);
        return ToItem(b);
    }

    public async Task<BranchItem> UpdateAsync(Guid id, SaveBranchRequest req, CancellationToken ct)
    {
        var b = await db.Branches.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Branch");
        var code = req.Code.Trim().ToUpperInvariant();
        await EnsureUniqueAsync(id, code, ct);
        if (b.IsMain && !req.IsActive) throw new BusinessRuleException("The main branch cannot be deactivated.");
        b.Code = code; b.Name = req.Name.Trim(); b.Address = req.Address; b.Phone = req.Phone; b.IsActive = req.IsActive;
        await db.SaveChangesAsync(ct);
        return ToItem(b);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        var b = await db.Branches.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Branch");
        if (b.IsMain) throw new BusinessRuleException("The main branch cannot be deleted.");
        if (await db.Classes.AnyAsync(c => c.BranchId == id, ct)) throw new BusinessRuleException("Move or delete this branch's classes first.");
        db.Branches.Remove(b);
        await db.SaveChangesAsync(ct);
    }

    private async Task EnsureUniqueAsync(Guid? id, string code, CancellationToken ct)
    {
        if (await db.Branches.IgnoreQueryFiltersForTenant(db).AnyAsync(b => b.Id != id && b.Code == code, ct))
            throw new ConflictException($"Branch code '{code}' is already used.");
    }

    private static BranchItem ToItem(Branch b) => new(b.Id, b.Code, b.Name, b.Address, b.Phone, b.IsMain, b.IsActive);
}

// =====================================================================
// Academic sessions
// =====================================================================

public sealed class AcademicSessionService(IAppDbContext db)
{
    public async Task<IReadOnlyList<AcademicSessionItem>> ListAsync(CancellationToken ct) =>
        await db.AcademicSessions.AsNoTracking().OrderByDescending(s => s.StartDate)
            .Select(s => new AcademicSessionItem(s.Id, s.Name, s.StartDate, s.EndDate, s.IsCurrent, s.IsLocked,
                db.Sections.Count(x => x.AcademicSessionId == s.Id), db.Holidays.Count(h => h.AcademicSessionId == s.Id)))
            .ToListAsync(ct);

    public async Task<AcademicSessionItem> GetAsync(Guid id, CancellationToken ct) =>
        (await ListAsync(ct)).FirstOrDefault(s => s.Id == id) ?? throw new NotFoundException("Academic session");

    public async Task<AcademicSessionItem> CreateAsync(SaveAcademicSessionRequest req, CancellationToken ct)
    {
        var name = req.Name.Trim();
        await ValidateAsync(null, name, req.StartDate, req.EndDate, ct);
        var first = !await db.AcademicSessions.AnyAsync(ct);
        var s = new AcademicSession { Name = name, StartDate = req.StartDate, EndDate = req.EndDate, IsCurrent = first };
        db.AcademicSessions.Add(s);
        await db.SaveChangesAsync(ct);
        return await GetAsync(s.Id, ct);
    }

    public async Task<AcademicSessionItem> UpdateAsync(Guid id, SaveAcademicSessionRequest req, CancellationToken ct)
    {
        var s = await EditableAsync(id, ct);
        var name = req.Name.Trim();
        await ValidateAsync(id, name, req.StartDate, req.EndDate, ct);
        if (await db.Holidays.AnyAsync(h => h.AcademicSessionId == id && (h.FromDate < req.StartDate || h.ToDate > req.EndDate), ct))
            throw new BusinessRuleException("Some holidays fall outside the new dates. Adjust them first.");
        s.Name = name; s.StartDate = req.StartDate; s.EndDate = req.EndDate;
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    /// <summary>Makes this the current session. Two saves in one transaction keep the "one current" unique index happy.</summary>
    public async Task<AcademicSessionItem> SetCurrentAsync(Guid id, CancellationToken ct)
    {
        var target = await db.AcademicSessions.FirstOrDefaultAsync(s => s.Id == id, ct) ?? throw new NotFoundException("Academic session");
        if (target.IsLocked) throw new BusinessRuleException("A locked session cannot be made current. Unlock it first.");
        if (target.IsCurrent) return await GetAsync(id, ct);

        // Retrying execution strategy requires the whole transaction to be a retriable unit.
        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            foreach (var s in await db.AcademicSessions.Where(s => s.IsCurrent).ToListAsync(ct)) s.IsCurrent = false;
            await db.SaveChangesAsync(ct);
            target.IsCurrent = true;
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        });
        return await GetAsync(id, ct);
    }

    public async Task<AcademicSessionItem> SetLockedAsync(Guid id, bool locked, CancellationToken ct)
    {
        var s = await db.AcademicSessions.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Academic session");
        if (locked && s.IsCurrent) throw new BusinessRuleException("The current session cannot be locked. Make another session current first.");
        s.IsLocked = locked;
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        var s = await EditableAsync(id, ct);
        if (s.IsCurrent) throw new BusinessRuleException("The current session cannot be deleted.");
        if (await db.Sections.AnyAsync(x => x.AcademicSessionId == id, ct)
            || await db.Holidays.AnyAsync(x => x.AcademicSessionId == id, ct)
            || await db.StudentEnrollments.AnyAsync(x => x.AcademicSessionId == id, ct))
            throw new BusinessRuleException("This session already has sections, holidays or students and cannot be deleted.");
        db.AcademicSessions.Remove(s);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>New-year setup: copy sections and class-subject mapping from a previous session (class teachers are not copied).</summary>
    public async Task<CopyStructureResult> CopyStructureAsync(Guid targetId, CopyStructureRequest req, CancellationToken ct)
    {
        if (req.SourceSessionId == targetId) throw new BusinessRuleException("Choose a different session to copy from.");
        await EditableAsync(targetId, ct);
        if (!await db.AcademicSessions.AnyAsync(s => s.Id == req.SourceSessionId, ct)) throw new NotFoundException("Source session");

        int sections = 0, subjects = 0, skipped = 0;
        if (req.CopySections)
        {
            var existing = (await db.Sections.Where(s => s.AcademicSessionId == targetId).Select(s => new { s.ClassId, s.Name }).ToListAsync(ct))
                .Select(x => (x.ClassId, x.Name)).ToHashSet();
            foreach (var src in await db.Sections.AsNoTracking().Where(s => s.AcademicSessionId == req.SourceSessionId).ToListAsync(ct))
            {
                if (!existing.Add((src.ClassId, src.Name))) { skipped++; continue; }
                db.Sections.Add(new Section { ClassId = src.ClassId, AcademicSessionId = targetId, Name = src.Name, Capacity = src.Capacity, RoomNumber = src.RoomNumber });
                sections++;
            }
        }
        if (req.CopyClassSubjects)
        {
            var existing = (await db.ClassSubjects.Where(s => s.AcademicSessionId == targetId).Select(s => new { s.ClassId, s.SubjectId }).ToListAsync(ct))
                .Select(x => (x.ClassId, x.SubjectId)).ToHashSet();
            foreach (var src in await db.ClassSubjects.AsNoTracking().Where(s => s.AcademicSessionId == req.SourceSessionId).ToListAsync(ct))
            {
                if (!existing.Add((src.ClassId, src.SubjectId))) { skipped++; continue; }
                db.ClassSubjects.Add(new ClassSubject { ClassId = src.ClassId, SubjectId = src.SubjectId, AcademicSessionId = targetId, PeriodsPerWeek = src.PeriodsPerWeek });
                subjects++;
            }
        }
        await db.SaveChangesAsync(ct);
        return new CopyStructureResult(sections, subjects, skipped);
    }

    internal async Task<AcademicSession> EditableAsync(Guid id, CancellationToken ct)
    {
        var s = await db.AcademicSessions.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Academic session");
        if (s.IsLocked) throw new BusinessRuleException($"Session {s.Name} is locked. Unlock it to make changes.");
        return s;
    }

    private async Task ValidateAsync(Guid? id, string name, DateOnly start, DateOnly end, CancellationToken ct)
    {
        if (await db.AcademicSessions.AnyAsync(s => s.Id != id && s.Name == name, ct))
            throw new ConflictException($"A session named '{name}' already exists.");
        var clash = await db.AcademicSessions.Where(s => s.Id != id && s.StartDate <= end && s.EndDate >= start)
            .Select(s => s.Name).FirstOrDefaultAsync(ct);
        if (clash is not null) throw new BusinessRuleException($"These dates overlap session {clash}.");
    }
}

// =====================================================================
// Classes, sections, class subjects
// =====================================================================

public sealed class ClassService(IAppDbContext db, AcademicSessionService sessions)
{
    /// <summary>Classes with their sections for one session (default: current session).</summary>
    public async Task<IReadOnlyList<ClassItem>> ListAsync(Guid? sessionId, CancellationToken ct)
    {
        var sid = sessionId ?? await db.AcademicSessions.Where(s => s.IsCurrent).Select(s => (Guid?)s.Id).FirstOrDefaultAsync(ct);
        var classes = await db.Classes.AsNoTracking().OrderBy(c => c.DisplayOrder).ThenBy(c => c.Name).ToListAsync(ct);
        var sections = sid is null ? [] : await SectionQuery(s => s.AcademicSessionId == sid).ToListAsync(ct);
        return classes.Select(c => new ClassItem(c.Id, c.Name, c.DisplayOrder, c.BranchId,
            sections.Where(s => s.ClassId == c.Id).OrderBy(s => s.Name).ToList())).ToList();
    }

    public async Task<ClassItem> CreateAsync(SaveClassRequest req, CancellationToken ct)
    {
        var name = req.Name.Trim();
        await ValidateClassAsync(null, name, req.BranchId, ct);
        var c = new SchoolClass { Name = name, DisplayOrder = req.DisplayOrder, BranchId = req.BranchId };
        db.Classes.Add(c);
        await db.SaveChangesAsync(ct);
        return new ClassItem(c.Id, c.Name, c.DisplayOrder, c.BranchId, []);
    }

    public async Task<ClassItem> UpdateAsync(Guid id, SaveClassRequest req, CancellationToken ct)
    {
        var c = await db.Classes.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Class");
        var name = req.Name.Trim();
        await ValidateClassAsync(id, name, req.BranchId, ct);
        c.Name = name; c.DisplayOrder = req.DisplayOrder; c.BranchId = req.BranchId;
        await db.SaveChangesAsync(ct);
        return (await ListAsync(null, ct)).First(x => x.Id == id);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        var c = await db.Classes.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Class");
        if (await db.Sections.AnyAsync(s => s.ClassId == id, ct))
            throw new BusinessRuleException("Delete this class's sections first (in every session).");
        db.Classes.Remove(c);
        await db.SaveChangesAsync(ct);
    }

    // ---- Sections ----

    public async Task<SectionItem> CreateSectionAsync(SaveSectionRequest req, CancellationToken ct)
    {
        await sessions.EditableAsync(req.AcademicSessionId, ct);
        if (!await db.Classes.AnyAsync(c => c.Id == req.ClassId, ct)) throw new NotFoundException("Class");
        var name = req.Name.Trim().ToUpperInvariant();
        if (await db.Sections.AnyAsync(s => s.ClassId == req.ClassId && s.AcademicSessionId == req.AcademicSessionId && s.Name == name, ct))
            throw new ConflictException($"Section {name} already exists for this class in this session.");
        var s = new Section
        {
            ClassId = req.ClassId, AcademicSessionId = req.AcademicSessionId, Name = name, Capacity = req.Capacity,
            RoomNumber = Blank(req.RoomNumber)      // class teacher is set via PUT /sections/{id}/class-teacher (enforces one section per teacher)
        };
        db.Sections.Add(s);
        await db.SaveChangesAsync(ct);
        return await SectionQuery(x => x.Id == s.Id).FirstAsync(ct);
    }

    public async Task<SectionItem> UpdateSectionAsync(Guid id, SaveSectionRequest req, CancellationToken ct)
    {
        var s = await db.Sections.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Section");
        await sessions.EditableAsync(s.AcademicSessionId, ct);
        if (req.ClassId != s.ClassId || req.AcademicSessionId != s.AcademicSessionId)
            throw new BusinessRuleException("A section cannot be moved to another class or session. Create a new section instead.");
        var name = req.Name.Trim().ToUpperInvariant();
        if (await db.Sections.AnyAsync(x => x.Id != id && x.ClassId == s.ClassId && x.AcademicSessionId == s.AcademicSessionId && x.Name == name, ct))
            throw new ConflictException($"Section {name} already exists for this class in this session.");
        var enrolled = await db.StudentEnrollments.CountAsync(e => e.SectionId == id && e.IsCurrent, ct);
        if (req.Capacity < enrolled) throw new BusinessRuleException($"Capacity cannot be below the {enrolled} students already enrolled.");

        s.Name = name; s.Capacity = req.Capacity; s.RoomNumber = Blank(req.RoomNumber);   // class teacher: dedicated endpoint
        await db.SaveChangesAsync(ct);
        return await SectionQuery(x => x.Id == id).FirstAsync(ct);
    }

    public async Task DeleteSectionAsync(Guid id, CancellationToken ct)
    {
        var s = await db.Sections.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Section");
        await sessions.EditableAsync(s.AcademicSessionId, ct);
        if (await db.StudentEnrollments.AnyAsync(e => e.SectionId == id, ct)) throw new BusinessRuleException("This section has students.");
        if (await db.TeacherAssignments.AnyAsync(a => a.SectionId == id, ct)) throw new BusinessRuleException("Remove this section's teacher assignments first.");
        db.Sections.Remove(s);
        await db.SaveChangesAsync(ct);
    }

    // ---- Class subjects ----

    public async Task<IReadOnlyList<ClassSubjectItem>> GetSubjectsAsync(Guid classId, Guid sessionId, CancellationToken ct)
    {
        if (!await db.Classes.AnyAsync(c => c.Id == classId, ct)) throw new NotFoundException("Class");
        return await (from cs in db.ClassSubjects
                      join s in db.Subjects on cs.SubjectId equals s.Id
                      where cs.ClassId == classId && cs.AcademicSessionId == sessionId
                      orderby s.Name
                      select new ClassSubjectItem(s.Id, s.Code, s.Name, cs.PeriodsPerWeek)).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<ClassSubjectItem>> SetSubjectsAsync(Guid classId, SetClassSubjectsRequest req, CancellationToken ct)
    {
        if (!await db.Classes.AnyAsync(c => c.Id == classId, ct)) throw new NotFoundException("Class");
        await sessions.EditableAsync(req.AcademicSessionId, ct);

        var wantedIds = req.Subjects.Select(s => s.SubjectId).ToList();
        var known = await db.Subjects.Where(s => wantedIds.Contains(s.Id)).Select(s => s.Id).ToListAsync(ct);
        if (known.Count != wantedIds.Count) throw new BusinessRuleException("One or more subjects do not exist.");

        var current = await db.ClassSubjects.Where(cs => cs.ClassId == classId && cs.AcademicSessionId == req.AcademicSessionId).ToListAsync(ct);
        var removed = current.Where(cs => !wantedIds.Contains(cs.SubjectId)).ToList();
        if (removed.Count > 0)
        {
            var removedIds = removed.Select(r => r.SubjectId).ToList();
            var inUse = await (from a in db.TeacherAssignments
                               join sec in db.Sections on a.SectionId equals sec.Id
                               where sec.ClassId == classId && a.AcademicSessionId == req.AcademicSessionId && removedIds.Contains(a.SubjectId)
                               select a.SubjectId).AnyAsync(ct);
            if (inUse) throw new BusinessRuleException("A subject you removed has teachers assigned in this class. Remove those assignments first.");
            foreach (var r in removed) db.ClassSubjects.Remove(r);
        }
        foreach (var entry in req.Subjects)
        {
            var existing = current.FirstOrDefault(cs => cs.SubjectId == entry.SubjectId);
            if (existing is null)
                db.ClassSubjects.Add(new ClassSubject { ClassId = classId, SubjectId = entry.SubjectId, AcademicSessionId = req.AcademicSessionId, PeriodsPerWeek = entry.PeriodsPerWeek });
            else existing.PeriodsPerWeek = entry.PeriodsPerWeek;
        }
        await db.SaveChangesAsync(ct);
        return await GetSubjectsAsync(classId, req.AcademicSessionId, ct);
    }

    private IQueryable<SectionItem> SectionQuery(System.Linq.Expressions.Expression<Func<Section, bool>> filter) =>
        from s in db.Sections.AsNoTracking().Where(filter)
        join c in db.Classes on s.ClassId equals c.Id
        join t in db.Teachers on s.ClassTeacherId equals (Guid?)t.Id into tj
        from t in tj.DefaultIfEmpty()
        select new SectionItem(s.Id, s.ClassId, c.Name, s.AcademicSessionId, s.Name, s.Capacity, s.ClassTeacherId,
            t == null ? null : t.FullName, s.RoomNumber, db.StudentEnrollments.Count(e => e.SectionId == s.Id && (e.IsCurrent || e.LeftOn >= s.AcademicSession.EndDate)));

    private async Task ValidateClassAsync(Guid? id, string name, Guid? branchId, CancellationToken ct)
    {
        if (await db.Classes.AnyAsync(c => c.Id != id && c.Name.ToLower() == name.ToLower(), ct))
            throw new ConflictException($"Class '{name}' already exists.");
        if (branchId is not null && !await db.Branches.AnyAsync(b => b.Id == branchId, ct))
            throw new BusinessRuleException("Branch not found.");
    }

    private async Task ValidateTeacherAsync(Guid? teacherId, CancellationToken ct)
    {
        if (teacherId is not null && !await db.Teachers.AnyAsync(t => t.Id == teacherId && t.IsActive, ct))
            throw new BusinessRuleException("Class teacher not found or inactive.");
    }

    private static string? Blank(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
}

// =====================================================================
// Subjects
// =====================================================================

public sealed class SubjectService(IAppDbContext db)
{
    public async Task<IReadOnlyList<SubjectItem>> ListAsync(CancellationToken ct) =>
        await db.Subjects.AsNoTracking().OrderBy(s => s.Name)
            .Select(s => new SubjectItem(s.Id, s.Code, s.Name, s.HasPractical, s.IsElective)).ToListAsync(ct);

    public async Task<SubjectItem> CreateAsync(SaveSubjectRequest req, CancellationToken ct)
    {
        var code = req.Code.Trim().ToUpperInvariant();
        await EnsureUniqueAsync(null, code, req.Name, ct);
        var s = new Subject { Code = code, Name = req.Name.Trim(), HasPractical = req.HasPractical, IsElective = req.IsElective };
        db.Subjects.Add(s);
        await db.SaveChangesAsync(ct);
        return new SubjectItem(s.Id, s.Code, s.Name, s.HasPractical, s.IsElective);
    }

    public async Task<SubjectItem> UpdateAsync(Guid id, SaveSubjectRequest req, CancellationToken ct)
    {
        var s = await db.Subjects.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Subject");
        var code = req.Code.Trim().ToUpperInvariant();
        await EnsureUniqueAsync(id, code, req.Name, ct);
        s.Code = code; s.Name = req.Name.Trim(); s.HasPractical = req.HasPractical; s.IsElective = req.IsElective;
        await db.SaveChangesAsync(ct);
        return new SubjectItem(s.Id, s.Code, s.Name, s.HasPractical, s.IsElective);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        var s = await db.Subjects.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Subject");
        if (await db.ClassSubjects.AnyAsync(cs => cs.SubjectId == id, ct) || await db.TeacherAssignments.AnyAsync(a => a.SubjectId == id, ct))
            throw new BusinessRuleException("This subject is assigned to classes or teachers.");
        db.Subjects.Remove(s);
        await db.SaveChangesAsync(ct);
    }

    private async Task EnsureUniqueAsync(Guid? id, string code, string name, CancellationToken ct)
    {
        // Soft-deleted rows still hold the unique index, so check them too.
        if (await db.Subjects.IgnoreQueryFiltersForTenant(db).AnyAsync(s => s.Id != id && s.Code == code, ct))
            throw new ConflictException($"Subject code '{code}' is already used.");
        var n = name.Trim().ToLower();
        if (await db.Subjects.AnyAsync(s => s.Id != id && s.Name.ToLower() == n, ct))
            throw new ConflictException($"A subject named '{name.Trim()}' already exists.");
    }
}

internal static class TenantQueryExtensions
{
    /// <summary>
    /// Drops the soft-delete filter but keeps tenant isolation by re-applying the school id explicitly.
    /// Used for uniqueness checks against DB unique indexes that include soft-deleted rows.
    /// </summary>
    public static IQueryable<T> IgnoreQueryFiltersForTenant<T>(this DbSet<T> set, IAppDbContext db) where T : Domain.Common.TenantEntity
    {
        var school = ((ICurrentTenantSource)db).CurrentSchoolId;
        return set.IgnoreQueryFilters().Where(e => e.SchoolId == school);
    }
}

/// <summary>Exposes the DbContext's resolved school id (fail-closed Guid.Empty when none).</summary>
public interface ICurrentTenantSource
{
    Guid CurrentSchoolId { get; }
}
