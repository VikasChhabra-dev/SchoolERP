using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Attendance;
using SchoolERP.Application.Common;
using SchoolERP.Domain.Entities;

namespace SchoolERP.Application.Timetabling;

/// <summary>Section timetables: overview, the editor (draft → publish), copying, automatic generation and version history.</summary>
public sealed class TimetableService(IAppDbContext db, TimetableAccess access, TimetableSettingsService settings, TimetableLookup lookup,
    AttendanceCalendar calendar, IClock clock)
{
    private sealed record SectionInfo(Guid Id, Guid ClassId, string ClassName, string Name, string? Room, Guid SessionId, string SessionName,
        bool SessionLocked, DateOnly SessionStart, DateOnly SessionEnd);

    // ---------------- Overview ----------------

    public async Task<TimetableOverview> OverviewAsync(Guid? sessionId, CancellationToken ct)
    {
        access.EnsureRead();
        if (!await access.IsStaffAsync(ct)) throw new ForbiddenException();
        var session = sessionId is { } sid ? await db.AcademicSessions.AsNoTracking().FirstOrDefaultAsync(s => s.Id == sid, ct)
            : await db.AcademicSessions.AsNoTracking().FirstOrDefaultAsync(s => s.IsCurrent, ct);
        var days = await settings.DaysAsync(ct);
        if (session is null) return new TimetableOverview(null, null, false, days.Sum(d => d.Periods.Count), 0, 0, 0, [], access.CanManage);

        var today = await calendar.TodayAsync(ct);
        var sections = await db.Sections.AsNoTracking().Where(s => s.AcademicSessionId == session.Id).OrderBy(s => s.Class.DisplayOrder).ThenBy(s => s.Name)
            .Select(s => new { s.Id, s.ClassId, ClassName = s.Class.Name, s.Name, s.ClassTeacherId }).ToListAsync(ct);
        var ids = sections.Select(s => s.Id).ToList();
        var versions = await db.Timetables.AsNoTracking().Where(t => ids.Contains(t.SectionId))
            .Select(t => new { t.Id, t.SectionId, t.IsPublished, t.EffectiveFrom, t.EffectiveTo, Planned = t.Periods.Count(p => p.SubjectId != null) }).ToListAsync(ct);
        var required = await db.ClassSubjects.AsNoTracking().Where(c => c.AcademicSessionId == session.Id).GroupBy(c => c.ClassId)
            .Select(g => new { g.Key, Total = g.Sum(c => c.PeriodsPerWeek), Subjects = g.Select(c => c.SubjectId).ToList() }).ToDictionaryAsync(x => x.Key, ct);
        var assigned = await db.TeacherAssignments.AsNoTracking().Where(a => a.AcademicSessionId == session.Id).Select(a => new { a.SectionId, a.SubjectId }).ToListAsync(ct);
        var teachers = await lookup.TeacherNamesAsync(sections.Where(s => s.ClassTeacherId != null).Select(s => s.ClassTeacherId!.Value), ct);

        var items = sections.Select(s =>
        {
            var mine = versions.Where(v => v.SectionId == s.Id).ToList();
            var current = mine.Where(v => v.IsPublished && v.EffectiveFrom <= today && (v.EffectiveTo == null || v.EffectiveTo >= today)).MaxBy(v => v.EffectiveFrom);
            var upcoming = mine.Where(v => v.IsPublished && v.EffectiveFrom > today).MinBy(v => v.EffectiveFrom);
            var draft = mine.FirstOrDefault(v => !v.IsPublished);
            var req = required.GetValueOrDefault(s.ClassId);
            var noTeacher = req?.Subjects.Count(sub => !assigned.Any(a => a.SectionId == s.Id && a.SubjectId == sub)) ?? 0;
            return new SectionTimetableStatus(s.Id, s.ClassId, s.ClassName, s.Name, s.ClassTeacherId is { } ct2 ? teachers.GetValueOrDefault(ct2) : null,
                current?.Id, current?.EffectiveFrom, upcoming?.Id, upcoming?.EffectiveFrom, draft?.Id, draft?.EffectiveFrom,
                req?.Total ?? 0, (current ?? upcoming ?? draft)?.Planned ?? 0, noTeacher);
        }).ToList();
        return new TimetableOverview(session.Id, session.Name, session.IsLocked, days.Sum(d => d.Periods.Count), items.Count,
            items.Count(i => i.CurrentId is not null || i.UpcomingId is not null), items.Count(i => i.DraftId is not null), items, access.CanManage);
    }

    // ---------------- Editor ----------------

    /// <summary>A section's timetable: the draft (for managers) or the version in force, or a given version.</summary>
    public async Task<TimetableEditor> EditorAsync(Guid sectionId, Guid? versionId, CancellationToken ct)
    {
        access.EnsureRead();
        if (!await access.IsStaffAsync(ct)) throw new ForbiddenException();
        var section = await SectionAsync(sectionId, ct);
        var today = await calendar.TodayAsync(ct);
        var versions = await db.Timetables.AsNoTracking().Where(t => t.SectionId == sectionId).OrderByDescending(t => t.IsPublished ? 0 : 1).ThenByDescending(t => t.EffectiveFrom)
            .Select(t => new { t.Id, t.IsPublished, t.EffectiveFrom, t.EffectiveTo, t.PublishedAt, t.PublishedByUserId, t.Notes, Periods = t.Periods.Count(p => p.SubjectId != null) }).ToListAsync(ct);
        var publishers = await db.Users.IgnoreQueryFilters().AsNoTracking().Where(u => versions.Select(v => v.PublishedByUserId).Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var history = versions.Select(v => new TimetableVersion(v.Id, v.IsPublished, v.EffectiveFrom, v.EffectiveTo, v.PublishedAt,
            v.PublishedByUserId is { } u ? publishers.GetValueOrDefault(u) : null, v.Notes, v.Periods, State(v.IsPublished, v.EffectiveFrom, v.EffectiveTo, today))).ToList();

        TimetableVersion? shown = versionId is { } vid ? history.FirstOrDefault(h => h.Id == vid) ?? throw new NotFoundException("Timetable")
            : (access.CanManage ? history.FirstOrDefault(h => h.State == "draft") : null)
              ?? history.FirstOrDefault(h => h.State == "current") ?? history.FirstOrDefault(h => h.State == "upcoming") ?? history.FirstOrDefault(h => h.State == "past");
        if (shown is { State: "draft" } && !access.CanManage) shown = null;

        var cells = shown is null ? [] : await db.TimetablePeriods.AsNoTracking().Where(p => p.TimetableId == shown.Id && p.SubjectId != null)
            .Select(p => new GridCell(sectionId, p.Day, p.PeriodNumber, p.SubjectId, p.TeacherId, p.Room)).ToListAsync(ct);
        return await BuildEditorAsync(section, shown, cells, history, today, ct);
    }

    private async Task<TimetableEditor> BuildEditorAsync(SectionInfo section, TimetableVersion? shown, IReadOnlyList<GridCell> cells, IReadOnlyList<TimetableVersion> history,
        DateOnly today, CancellationToken ct)
    {
        var days = await settings.DaysAsync(ct);
        var rules = await settings.GetAsync(ct);
        var subjects = await SubjectsForAsync(section, cells, ct);
        var from = shown?.EffectiveFrom ?? today;
        var others = await OthersAsync(section.Id, shown?.State == "past" ? from : (from < today ? today : from), shown?.EffectiveTo, ct);
        var clashes = TimetableMath.Clashes(cells, others);
        var sectionNames = await lookup.SectionNamesAsync(clashes.Select(c => c.OtherSectionId), ct);
        var teacherNames = await lookup.TeacherNamesAsync(cells.Where(c => c.TeacherId != null).Select(c => c.TeacherId!.Value).Concat(clashes.Where(c => c.TeacherId != null).Select(c => c.TeacherId!.Value)), ct);
        var subjectNames = await lookup.SubjectsAsync(cells.Where(c => c.SubjectId != null).Select(c => c.SubjectId!.Value), ct);

        var allowed = subjects.ToDictionary(s => s.SubjectId, s => s.Teachers.Select(t => t.TeacherId).ToHashSet());
        var load = others.Concat(cells).Where(c => c.TeacherId != null).GroupBy(c => (c.TeacherId!.Value, c.Day)).ToDictionary(g => g.Key, g => g.Count());
        var cellViews = cells.OrderBy(c => ((int)c.Day + 6) % 7).ThenBy(c => c.Period).Select(c =>
        {
            var warnings = new List<string>();
            var plan = days.FirstOrDefault(d => d.Day == c.Day);
            if (plan is null) warnings.Add($"{c.Day} is not a working day.");
            else if (c.Period > plan.Periods.Count) warnings.Add($"Only {plan.Periods.Count} periods run on {c.Day}.");
            if (c.SubjectId is { } s && !allowed.ContainsKey(s)) warnings.Add("This subject is no longer taught in this class.");
            if (c.TeacherId is null) warnings.Add("No teacher.");
            else if (c.SubjectId is { } s2 && allowed.TryGetValue(s2, out var ts) && !ts.Contains(c.TeacherId.Value)) warnings.Add("This teacher isn't assigned to this subject for the section.");
            if (c.TeacherId is { } t && load.GetValueOrDefault((t, c.Day)) > rules.MaxTeacherPeriodsPerDay) warnings.Add($"{teacherNames.GetValueOrDefault(t)} has more than {rules.MaxTeacherPeriodsPerDay} periods on {c.Day}.");
            var sub = c.SubjectId is { } sid && subjectNames.TryGetValue(sid, out var sn) ? sn : default;
            return new CellView(c.Day, c.Period, c.SubjectId, sub.Code, sub.Name, c.TeacherId, c.TeacherId is { } tid ? teacherNames.GetValueOrDefault(tid) : null, c.Room, warnings);
        }).ToList();
        var clashViews = clashes.Select(c =>
        {
            var other = sectionNames.GetValueOrDefault(c.OtherSectionId) ?? "another section";
            var msg = c.Kind == "teacher" ? $"{teacherNames.GetValueOrDefault(c.TeacherId!.Value)} also teaches {other} on {c.Day}, period {c.Period}."
                : $"Room {c.Room} is also used by {other} on {c.Day}, period {c.Period}.";
            return new ClashView(c.Kind, c.Day, c.Period, msg, c.OtherSectionId, other);
        }).ToList();
        return new TimetableEditor(section.Id, section.ClassId, section.ClassName, section.Name, section.Room, section.SessionId, section.SessionName, section.SessionLocked,
            today, days, shown, cellViews, subjects, clashViews, history, access.CanManage && !section.SessionLocked);
    }

    /// <summary>Class subjects with periods per week, planned count and the teachers assigned to the section for each.</summary>
    private async Task<List<TimetableSubject>> SubjectsForAsync(SectionInfo section, IReadOnlyList<GridCell> cells, CancellationToken ct)
    {
        var planned = TimetableMath.Planned(cells);
        var subjects = await db.ClassSubjects.AsNoTracking().Where(c => c.ClassId == section.ClassId && c.AcademicSessionId == section.SessionId)
            .OrderBy(c => c.Subject.Name).Select(c => new { c.SubjectId, c.Subject.Code, c.Subject.Name, c.PeriodsPerWeek }).ToListAsync(ct);
        var teachers = await db.TeacherAssignments.AsNoTracking().Where(a => a.SectionId == section.Id && a.AcademicSessionId == section.SessionId && a.Teacher.IsActive)
            .Select(a => new { a.SubjectId, a.TeacherId, a.Teacher.FullName }).ToListAsync(ct);
        return subjects.Select(s => new TimetableSubject(s.SubjectId, s.Code, s.Name, s.PeriodsPerWeek, planned.GetValueOrDefault(s.SubjectId),
            teachers.Where(t => t.SubjectId == s.SubjectId).OrderBy(t => t.FullName).Select(t => new TeacherOption(t.TeacherId, t.FullName)).ToList())).ToList();
    }

    /// <summary>Cells of other sections' published timetables in force at any time in [from, to] (to = open-ended when null).</summary>
    private async Task<List<GridCell>> OthersAsync(Guid sectionId, DateOnly from, DateOnly? to, CancellationToken ct) =>
        await db.TimetablePeriods.AsNoTracking()
            .Where(p => p.SubjectId != null && p.Timetable.SectionId != sectionId && p.Timetable.IsPublished
                        && (p.Timetable.EffectiveTo == null || p.Timetable.EffectiveTo >= from) && (to == null || p.Timetable.EffectiveFrom <= to))
            .Select(p => new GridCell(p.Timetable.SectionId, p.Day, p.PeriodNumber, p.SubjectId, p.TeacherId, p.Room)).ToListAsync(ct);

    // ---------------- Drafts ----------------

    public async Task<TimetableEditor> NewDraftAsync(Guid sectionId, NewDraftRequest req, CancellationToken ct)
    {
        access.EnsureManage();
        var section = await EditableSectionAsync(sectionId, ct);
        if (await db.Timetables.AnyAsync(t => t.SectionId == sectionId && !t.IsPublished, ct))
            throw new BusinessRuleException("This section already has a draft. Open it, or discard it first.");
        var today = await calendar.TodayAsync(ct);
        var from = Clamp(req.EffectiveFrom ?? today, section, today);

        if (req.Source == "generate")
        {
            await GenerateAsync(new GenerateRequest([sectionId], false, from), ct);
            return await EditorAsync(sectionId, null, ct);
        }

        var draft = new Timetable { SectionId = sectionId, AcademicSessionId = section.SessionId, EffectiveFrom = from, IsPublished = false };
        db.Timetables.Add(draft);
        var copyFrom = req.Source switch
        {
            "current" => await InForceIdAsync(sectionId, today, ct) ?? throw new BusinessRuleException("This section has no published timetable to copy."),
            "section" => await InForceIdAsync(req.FromSectionId!.Value, today, ct) ?? await db.Timetables.Where(t => t.SectionId == req.FromSectionId && !t.IsPublished).Select(t => (Guid?)t.Id).FirstOrDefaultAsync(ct)
                         ?? throw new BusinessRuleException("The section to copy has no timetable."),
            _ => (Guid?)null
        };
        if (copyFrom is { } src)
        {
            var srcSection = await db.Timetables.Where(t => t.Id == src).Select(t => t.SectionId).FirstAsync(ct);
            var allowed = req.Source == "section" ? await AssignmentsAsync(sectionId, section.SessionId, ct) : null;
            var rows = await db.TimetablePeriods.AsNoTracking().Where(p => p.TimetableId == src).ToListAsync(ct);
            foreach (var p in rows)
            {
                // Copying another section keeps subjects; teachers are swapped for this section's teacher of the subject.
                var teacher = srcSection == sectionId || allowed is null ? p.TeacherId
                    : p.SubjectId is { } s && allowed.TryGetValue(s, out var ts) ? (p.TeacherId is { } t && ts.Contains(t) ? t : ts.FirstOrDefault()) : null;
                db.TimetablePeriods.Add(new TimetablePeriod { TimetableId = draft.Id, Day = p.Day, PeriodNumber = p.PeriodNumber, StartTime = p.StartTime, EndTime = p.EndTime,
                    IsBreak = p.IsBreak, SubjectId = p.SubjectId, TeacherId = teacher == Guid.Empty ? null : teacher, Room = srcSection == sectionId ? p.Room : null });
            }
        }
        await db.SaveChangesAsync(ct);
        return await EditorAsync(sectionId, draft.Id, ct);
    }

    public async Task<TimetableEditor> SaveDraftAsync(Guid sectionId, SaveDraftRequest req, CancellationToken ct)
    {
        access.EnsureManage();
        var section = await EditableSectionAsync(sectionId, ct);
        var draft = await db.Timetables.FirstOrDefaultAsync(t => t.SectionId == sectionId && !t.IsPublished, ct)
                    ?? throw new BusinessRuleException("Start a draft first.");
        var today = await calendar.TodayAsync(ct);
        var days = await settings.DaysAsync(ct);
        var subjects = await SubjectsForAsync(section, [], ct);

        var cells = req.Cells.Where(c => c.SubjectId is not null).ToList();
        var dup = cells.GroupBy(c => (c.Day, c.Period)).FirstOrDefault(g => g.Count() > 1);
        if (dup is not null) throw new BusinessRuleException($"{dup.Key.Day}, period {dup.Key.Period} appears twice.");
        foreach (var c in cells)
        {
            var plan = days.FirstOrDefault(d => d.Day == c.Day) ?? throw new BusinessRuleException($"{c.Day} is not a working day.");
            if (c.Period > plan.Periods.Count) throw new BusinessRuleException($"Only {plan.Periods.Count} periods run on {c.Day}.");
            var subject = subjects.FirstOrDefault(s => s.SubjectId == c.SubjectId) ?? throw new BusinessRuleException("A period has a subject that isn't taught in this class.");
            if (c.TeacherId is { } t && subject.Teachers.All(x => x.TeacherId != t))
                throw new BusinessRuleException($"The teacher chosen for {subject.Name} on {c.Day}, period {c.Period} isn't assigned to teach {subject.Name} in {section.ClassName} {section.Name}. Assign them under Teachers first.");
        }

        draft.EffectiveFrom = Clamp(req.EffectiveFrom, section, today);
        draft.Notes = string.IsNullOrWhiteSpace(req.Notes) ? null : req.Notes.Trim();
        var existing = await db.TimetablePeriods.Where(p => p.TimetableId == draft.Id).ToListAsync(ct);
        db.TimetablePeriods.RemoveRange(existing);
        foreach (var c in cells)
        {
            var time = days.First(d => d.Day == c.Day).Periods[c.Period - 1];
            db.TimetablePeriods.Add(new TimetablePeriod { TimetableId = draft.Id, Day = c.Day, PeriodNumber = c.Period, StartTime = time.Start, EndTime = time.End,
                SubjectId = c.SubjectId, TeacherId = c.TeacherId, Room = string.IsNullOrWhiteSpace(c.Room) ? null : c.Room.Trim() });
        }
        await db.SaveChangesAsync(ct);
        return await EditorAsync(sectionId, draft.Id, ct);
    }

    public async Task DiscardDraftAsync(Guid sectionId, CancellationToken ct)
    {
        access.EnsureManage();
        var draft = await db.Timetables.Include(t => t.Periods).FirstOrDefaultAsync(t => t.SectionId == sectionId && !t.IsPublished, ct)
                    ?? throw new NotFoundException("Draft");
        db.TimetablePeriods.RemoveRange(draft.Periods);
        db.Timetables.Remove(draft);
        await db.SaveChangesAsync(ct);
    }

    // ---------------- Publish ----------------

    /// <summary>
    /// Makes the draft the section's timetable from a date (today or later, inside the session, after the start of every
    /// version already published). The version in force then ends the day before. Refused while any teacher or room
    /// clashes with another section. Covers already arranged on or after that date for the old timetable are removed.
    /// </summary>
    public async Task<PublishResult> PublishAsync(Guid sectionId, PublishRequest req, CancellationToken ct)
    {
        access.EnsureManage();
        var section = await EditableSectionAsync(sectionId, ct);
        var today = await calendar.TodayAsync(ct);
        var from = req.EffectiveFrom;
        if (from < today) throw new BusinessRuleException("A timetable can start today or later, not in the past.");
        if (from < section.SessionStart || from > section.SessionEnd) throw new BusinessRuleException($"Choose a date inside session {section.SessionName}.");

        var strategy = db.Database.CreateExecutionStrategy();
        var removed = 0;
        await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var draft = await db.Timetables.Include(t => t.Periods).FirstOrDefaultAsync(t => t.SectionId == sectionId && !t.IsPublished, ct)
                        ?? throw new BusinessRuleException("There is no draft to publish.");
            var cells = draft.Periods.Where(p => p.SubjectId != null).Select(p => new GridCell(sectionId, p.Day, p.PeriodNumber, p.SubjectId, p.TeacherId, p.Room)).ToList();
            if (cells.Count == 0) throw new BusinessRuleException("The draft is empty.");
            var days = await settings.DaysAsync(ct);
            var bad = cells.FirstOrDefault(c => days.FirstOrDefault(d => d.Day == c.Day) is not { } plan || c.Period > plan.Periods.Count);
            if (bad is not null) throw new BusinessRuleException($"{bad.Day}, period {bad.Period} no longer runs in the bell schedule. Remove it before publishing.");

            var clashes = TimetableMath.Clashes(cells, await OthersAsync(sectionId, from, null, ct));
            if (clashes.Count > 0)
            {
                var names = await lookup.SectionNamesAsync(clashes.Select(c => c.OtherSectionId), ct);
                var teachers = await lookup.TeacherNamesAsync(clashes.Where(c => c.TeacherId != null).Select(c => c.TeacherId!.Value), ct);
                var list = clashes.Take(5).Select(c => c.Kind == "teacher"
                    ? $"{teachers.GetValueOrDefault(c.TeacherId!.Value)} ({c.Day} P{c.Period}, also {names.GetValueOrDefault(c.OtherSectionId)})"
                    : $"room {c.Room} ({c.Day} P{c.Period}, also {names.GetValueOrDefault(c.OtherSectionId)})");
                throw new BusinessRuleException($"Fix {clashes.Count} clash(es) before publishing: {string.Join("; ", list)}.");
            }

            var published = await db.Timetables.Where(t => t.SectionId == sectionId && t.IsPublished).ToListAsync(ct);
            if (published.Any(p => p.EffectiveFrom >= from))
                throw new BusinessRuleException($"A timetable is already published from {published.Max(p => p.EffectiveFrom):dd MMM yyyy}. Choose a later date.");
            foreach (var p in published.Where(p => p.EffectiveTo == null || p.EffectiveTo >= from)) p.EffectiveTo = from.AddDays(-1);

            var oldPeriodIds = published.Select(p => p.Id).ToList();
            var staleCovers = await db.SubstituteAssignments.Where(s => s.SectionId == sectionId && s.Date >= from && oldPeriodIds.Contains(s.TimetablePeriod.TimetableId)).ToListAsync(ct);
            removed = staleCovers.Count;
            db.SubstituteAssignments.RemoveRange(staleCovers);

            draft.IsPublished = true; draft.EffectiveFrom = from; draft.EffectiveTo = null;
            draft.PublishedAt = clock.UtcNow; draft.PublishedByUserId = access.UserId;
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        });
        db.ChangeTracker.Clear();
        return new PublishResult(await EditorAsync(sectionId, null, ct), removed);
    }

    // ---------------- Generate ----------------

    /// <summary>
    /// Fills drafts automatically for the given sections (all sections of the current session when none are given). Each
    /// section gets its class subjects' periods per week with the teacher assigned to it, avoiding clashes with each other
    /// and with the published timetables of sections not being generated. Existing draft cells are kept when asked.
    /// </summary>
    public async Task<GenerateResult> GenerateAsync(GenerateRequest req, CancellationToken ct)
    {
        access.EnsureManage();
        var session = await db.AcademicSessions.AsNoTracking().FirstOrDefaultAsync(s => s.IsCurrent, ct) ?? throw new BusinessRuleException("There is no current session.");
        if (session.IsLocked) throw new BusinessRuleException("The current session is locked.");
        var today = await calendar.TodayAsync(ct);
        var from = req.EffectiveFrom is { } f ? (f < today ? today : f) : (today < session.StartDate ? session.StartDate : today);
        var sectionIds = req.SectionIds is { Count: > 0 } ? req.SectionIds.Distinct().ToList()
            : await db.Sections.Where(s => s.AcademicSessionId == session.Id).Select(s => s.Id).ToListAsync(ct);
        var sections = await db.Sections.AsNoTracking().Where(s => sectionIds.Contains(s.Id) && s.AcademicSessionId == session.Id)
            .Select(s => new { s.Id, s.ClassId, Label = s.Class.Name + " " + s.Name, s.Class.DisplayOrder, s.Name }).ToListAsync(ct);
        if (sections.Count == 0) throw new BusinessRuleException("Choose sections of the current session.");

        var rules = await settings.GetAsync(ct);
        var days = await settings.DaysAsync(ct);
        var classSubjects = await db.ClassSubjects.AsNoTracking().Where(c => c.AcademicSessionId == session.Id && c.PeriodsPerWeek > 0)
            .Select(c => new { c.ClassId, c.SubjectId, c.PeriodsPerWeek }).ToListAsync(ct);
        var assignments = await db.TeacherAssignments.AsNoTracking().Where(a => a.AcademicSessionId == session.Id && sectionIds.Contains(a.SectionId) && a.Teacher.IsActive)
            .OrderBy(a => a.Teacher.FullName).Select(a => new { a.SectionId, a.SubjectId, a.TeacherId }).ToListAsync(ct);
        var drafts = await db.Timetables.Include(t => t.Periods).Where(t => sectionIds.Contains(t.SectionId) && !t.IsPublished).ToListAsync(ct);

        var inputs = new List<SectionPlanInput>();
        foreach (var s in sections.OrderBy(s => s.DisplayOrder).ThenBy(s => s.Name))
        {
            var reqs = classSubjects.Where(c => c.ClassId == s.ClassId)
                .Select(c => new Requirement(c.SubjectId, assignments.FirstOrDefault(a => a.SectionId == s.Id && a.SubjectId == c.SubjectId)?.TeacherId, c.PeriodsPerWeek)).ToList();
            var draft = drafts.FirstOrDefault(d => d.SectionId == s.Id);
            var keep = req.KeepExistingCells && draft is not null
                ? draft.Periods.Where(p => p.SubjectId != null && days.Any(d => d.Day == p.Day && p.PeriodNumber <= d.Periods.Count))
                    .Select(p => new GridCell(s.Id, p.Day, p.PeriodNumber, p.SubjectId, p.TeacherId, p.Room)).ToList()
                : [];
            inputs.Add(new SectionPlanInput(s.Id, reqs, keep));
        }

        // Teachers are busy wherever other sections' published timetables (in force from the start date on) have them.
        var others = await db.TimetablePeriods.AsNoTracking()
            .Where(p => p.SubjectId != null && p.TeacherId != null && !sectionIds.Contains(p.Timetable.SectionId) && p.Timetable.IsPublished
                        && (p.Timetable.EffectiveTo == null || p.Timetable.EffectiveTo >= from))
            .Select(p => new { p.TeacherId, p.Day, p.PeriodNumber }).ToListAsync(ct);
        var busy = others.Select(o => (o.TeacherId!.Value, o.Day, o.PeriodNumber)).ToHashSet();

        var result = TimetableMath.Generate(days.Select(d => (d.Day, d.Periods.Count)).ToList(), inputs, busy,
            new GeneratorRules(rules.MaxSameSubjectPerDay, rules.MaxTeacherPeriodsPerDay));

        foreach (var s in sections)
        {
            var draft = drafts.FirstOrDefault(d => d.SectionId == s.Id);
            if (draft is null)
            {
                draft = new Timetable { SectionId = s.Id, AcademicSessionId = session.Id, EffectiveFrom = from, IsPublished = false, Notes = "Generated automatically" };
                db.Timetables.Add(draft);
            }
            else
            {
                db.TimetablePeriods.RemoveRange(draft.Periods);
                draft.EffectiveFrom = draft.EffectiveFrom < from ? from : draft.EffectiveFrom;
            }
            foreach (var c in result.Cells.Where(c => c.SectionId == s.Id))
            {
                var time = days.First(d => d.Day == c.Day).Periods[c.Period - 1];
                db.TimetablePeriods.Add(new TimetablePeriod { TimetableId = draft.Id, Day = c.Day, PeriodNumber = c.Period, StartTime = time.Start, EndTime = time.End,
                    SubjectId = c.SubjectId, TeacherId = c.TeacherId, Room = c.Room });
            }
        }
        await db.SaveChangesAsync(ct);

        var labels = sections.ToDictionary(s => s.Id, s => s.Label);
        var subjectNames = await lookup.SubjectsAsync(result.Unplaced.Select(u => u.SubjectId), ct);
        var noTeacher = inputs.SelectMany(i => i.Requirements.Where(r => r.TeacherId is null).Select(r => (i.SectionId, r.SubjectId))).ToList();
        var unplaced = result.Unplaced.Select(u => new UnplacedView(u.SectionId, labels[u.SectionId], subjectNames.GetValueOrDefault(u.SubjectId).Name ?? "?", u.Missing, u.Reason)).ToList();
        var noTeacherNames = await lookup.SubjectsAsync(noTeacher.Select(n => n.SubjectId), ct);
        unplaced.AddRange(noTeacher.Select(n => new UnplacedView(n.SectionId, labels[n.SectionId], noTeacherNames.GetValueOrDefault(n.SubjectId).Name ?? "?", 0,
            "placed without a teacher: no teacher is assigned to this subject for the section")));
        return new GenerateResult(sections.Count, result.Cells.Count, unplaced.OrderBy(u => u.Section).ToList(), []);
    }

    // ---------------- helpers ----------------

    private async Task<Guid?> InForceIdAsync(Guid sectionId, DateOnly date, CancellationToken ct)
    {
        var versions = await lookup.VersionsAsync([sectionId], date, DateOnly.MaxValue, ct);
        return (TimetableLookup.On(versions, sectionId, date) ?? versions.MinBy(v => v.From))?.Id;
    }

    private async Task<Dictionary<Guid, List<Guid>>> AssignmentsAsync(Guid sectionId, Guid sessionId, CancellationToken ct) =>
        (await db.TeacherAssignments.AsNoTracking().Where(a => a.SectionId == sectionId && a.AcademicSessionId == sessionId && a.Teacher.IsActive)
            .OrderBy(a => a.Teacher.FullName).Select(a => new { a.SubjectId, a.TeacherId }).ToListAsync(ct))
        .GroupBy(a => a.SubjectId).ToDictionary(g => g.Key, g => g.Select(a => a.TeacherId).ToList());

    private static DateOnly Clamp(DateOnly d, SectionInfo s, DateOnly today)
    {
        var min = today > s.SessionStart ? today : s.SessionStart;
        return d < min ? min : d > s.SessionEnd ? s.SessionEnd : d;
    }

    public static string State(bool published, DateOnly from, DateOnly? to, DateOnly today) =>
        !published ? "draft" : from > today ? "upcoming" : to is { } t && t < today ? "past" : "current";

    private async Task<SectionInfo> SectionAsync(Guid sectionId, CancellationToken ct) =>
        await db.Sections.AsNoTracking().Where(s => s.Id == sectionId)
            .Select(s => new SectionInfo(s.Id, s.ClassId, s.Class.Name, s.Name, s.RoomNumber, s.AcademicSessionId, s.AcademicSession.Name, s.AcademicSession.IsLocked,
                s.AcademicSession.StartDate, s.AcademicSession.EndDate)).FirstOrDefaultAsync(ct) ?? throw new NotFoundException("Section");

    private async Task<SectionInfo> EditableSectionAsync(Guid sectionId, CancellationToken ct)
    {
        var s = await SectionAsync(sectionId, ct);
        if (s.SessionLocked) throw new BusinessRuleException($"Session {s.SessionName} is locked, so its timetables can't change.");
        if (s.SessionEnd < await calendar.TodayAsync(ct)) throw new BusinessRuleException($"Session {s.SessionName} has ended.");
        return s;
    }
}
