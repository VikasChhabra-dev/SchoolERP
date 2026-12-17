namespace SchoolERP.Application.Timetabling;

/// <summary>A row of the bell schedule: a teaching period or a break (assembly, recess, lunch).</summary>
public sealed record BellSlot(string Label, TimeOnly Start, TimeOnly End, bool IsBreak);

/// <summary>A teaching period as it runs on a given kind of day.</summary>
public sealed record PeriodTime(int Number, string Label, TimeOnly Start, TimeOnly End);

/// <summary>One filled cell of a weekly grid, used for clash checks and the generator.</summary>
public sealed record GridCell(Guid SectionId, DayOfWeek Day, int Period, Guid? SubjectId, Guid? TeacherId, string? Room);

public sealed record Clash(string Kind, DayOfWeek Day, int Period, Guid? TeacherId, string? Room, Guid OtherSectionId);

/// <summary>What a section must be taught in a week: a subject, its teacher (null = none assigned) and periods per week.</summary>
public sealed record Requirement(Guid SubjectId, Guid? TeacherId, int PeriodsPerWeek);

public sealed record SectionPlanInput(Guid SectionId, IReadOnlyList<Requirement> Requirements, IReadOnlyList<GridCell> Fixed);

public sealed record GeneratorRules(int MaxSameSubjectPerDay = 2, int MaxTeacherPeriodsPerDay = 7, int Attempts = 40, int Seed = 2026);

public sealed record Unplaced(Guid SectionId, Guid SubjectId, int Missing, string Reason);

public sealed record GeneratorResult(IReadOnlyList<GridCell> Cells, IReadOnlyList<Unplaced> Unplaced);

public static class TimetableMath
{
    /// <summary>Teaching periods of a bell schedule, numbered 1..n in order (breaks are skipped).</summary>
    public static IReadOnlyList<PeriodTime> Periods(IReadOnlyList<BellSlot> slots)
    {
        var list = new List<PeriodTime>();
        foreach (var s in slots.OrderBy(s => s.Start))
            if (!s.IsBreak) list.Add(new PeriodTime(list.Count + 1, s.Label, s.Start, s.End));
        return list;
    }

    /// <summary>Problems with a bell schedule, or empty when it is usable.</summary>
    public static IReadOnlyList<string> Validate(IReadOnlyList<BellSlot> slots, string name)
    {
        var errors = new List<string>();
        if (slots.Count(s => !s.IsBreak) == 0) errors.Add($"The {name} needs at least one period.");
        if (slots.Count(s => !s.IsBreak) > 12) errors.Add($"The {name} can have at most 12 periods.");
        foreach (var s in slots)
        {
            if (string.IsNullOrWhiteSpace(s.Label)) errors.Add($"Every row of the {name} needs a name.");
            if (s.End <= s.Start) errors.Add($"'{s.Label}' in the {name} must end after it starts.");
        }
        var ordered = slots.OrderBy(s => s.Start).ToList();
        for (var i = 1; i < ordered.Count; i++)
            if (ordered[i].Start < ordered[i - 1].End) errors.Add($"'{ordered[i - 1].Label}' and '{ordered[i].Label}' overlap in the {name}.");
        return errors.Distinct().ToList();
    }

    /// <summary>
    /// Teacher and room clashes between a section's cells and other sections' cells. A teacher (or a room) can be in one
    /// place per day and period. Cells of the same section never clash with themselves.
    /// </summary>
    public static IReadOnlyList<Clash> Clashes(IEnumerable<GridCell> mine, IEnumerable<GridCell> others)
    {
        var byTeacher = others.Where(o => o.TeacherId is not null).GroupBy(o => (o.TeacherId!.Value, o.Day, o.Period)).ToDictionary(g => g.Key, g => g.First());
        var byRoom = others.Where(o => !string.IsNullOrWhiteSpace(o.Room)).GroupBy(o => (Norm(o.Room!), o.Day, o.Period)).ToDictionary(g => g.Key, g => g.First());
        var list = new List<Clash>();
        foreach (var c in mine)
        {
            if (c.TeacherId is { } t && byTeacher.TryGetValue((t, c.Day, c.Period), out var o) && o.SectionId != c.SectionId)
                list.Add(new Clash("teacher", c.Day, c.Period, t, null, o.SectionId));
            if (!string.IsNullOrWhiteSpace(c.Room) && byRoom.TryGetValue((Norm(c.Room!), c.Day, c.Period), out var r) && r.SectionId != c.SectionId)
                list.Add(new Clash("room", c.Day, c.Period, null, c.Room, r.SectionId));
        }
        return list;
    }

    /// <summary>Same teacher twice in one section's grid at the same time can't happen (one cell per slot), so only cross-section checks matter.</summary>
    public static string Norm(string room) => room.Trim().ToUpperInvariant();

    /// <summary>Planned periods per subject in one section's grid.</summary>
    public static Dictionary<Guid, int> Planned(IEnumerable<GridCell> cells) =>
        cells.Where(c => c.SubjectId is not null).GroupBy(c => c.SubjectId!.Value).ToDictionary(g => g.Key, g => g.Count());

    /// <summary>
    /// Builds weekly grids for several sections at once. Requirements are placed greedily, most-constrained teacher first,
    /// spreading each subject over the week (at most <see cref="GeneratorRules.MaxSameSubjectPerDay"/> a day, never two in a
    /// row when it can be avoided) without teacher clashes against <paramref name="busy"/> (other sections' published
    /// timetables) or each other. Fixed cells are kept as they are. The best of several seeded attempts (fewest periods left
    /// unplaced) is returned, so the result is repeatable for the same input.
    /// </summary>
    public static GeneratorResult Generate(IReadOnlyList<(DayOfWeek Day, int Periods)> days, IReadOnlyList<SectionPlanInput> sections,
        IReadOnlySet<(Guid Teacher, DayOfWeek Day, int Period)> busy, GeneratorRules? rules = null)
    {
        rules ??= new GeneratorRules();
        GeneratorResult? best = null;
        var bestMissing = int.MaxValue;
        for (var attempt = 0; attempt < Math.Max(1, rules.Attempts); attempt++)
        {
            var result = Attempt(days, sections, busy, rules, new Random(rules.Seed + attempt * 7919), attempt);
            var missing = result.Unplaced.Sum(u => u.Missing);
            if (missing < bestMissing) { best = result; bestMissing = missing; }
            if (missing == 0) break;
        }
        return best!;
    }

    private static GeneratorResult Attempt(IReadOnlyList<(DayOfWeek Day, int Periods)> days, IReadOnlyList<SectionPlanInput> sections,
        IReadOnlySet<(Guid, DayOfWeek, int)> busy, GeneratorRules rules, Random rng, int attempt)
    {
        var teacherBusy = new HashSet<(Guid, DayOfWeek, int)>(busy);
        var teacherDayLoad = new Dictionary<(Guid, DayOfWeek), int>();
        foreach (var (t, d, _) in busy) teacherDayLoad[(t, d)] = teacherDayLoad.GetValueOrDefault((t, d)) + 1;
        var cells = new List<GridCell>();
        var unplaced = new List<Unplaced>();

        // Total demand per teacher: busiest teachers are placed first, everywhere.
        var demand = sections.SelectMany(s => s.Requirements).Where(r => r.TeacherId is not null)
            .GroupBy(r => r.TeacherId!.Value).ToDictionary(g => g.Key, g => g.Sum(r => r.PeriodsPerWeek));

        var lessons = new List<(SectionPlanInput Section, Requirement Req)>();
        foreach (var s in sections)
        {
            foreach (var f in s.Fixed)
            {
                cells.Add(f);
                if (f.TeacherId is { } ft) { teacherBusy.Add((ft, f.Day, f.Period)); teacherDayLoad[(ft, f.Day)] = teacherDayLoad.GetValueOrDefault((ft, f.Day)) + 1; }
            }
            var fixedCount = Planned(s.Fixed);
            foreach (var r in s.Requirements)
                for (var i = fixedCount.GetValueOrDefault(r.SubjectId); i < r.PeriodsPerWeek; i++) lessons.Add((s, r));
        }
        // Most constrained first; a little shuffling between attempts finds other arrangements.
        lessons = lessons.OrderByDescending(l => l.Req.TeacherId is { } t ? demand.GetValueOrDefault(t) : 0)
            .ThenByDescending(l => l.Req.PeriodsPerWeek).ThenBy(_ => attempt == 0 ? 0 : rng.Next()).ToList();

        var grid = cells.ToDictionary(c => (c.SectionId, c.Day, c.Period), c => c);
        var subjectDay = new Dictionary<(Guid, DayOfWeek, Guid), int>();
        var filledDay = new Dictionary<(Guid, DayOfWeek), int>();
        foreach (var c in cells)
        {
            filledDay[(c.SectionId, c.Day)] = filledDay.GetValueOrDefault((c.SectionId, c.Day)) + 1;
            if (c.SubjectId is { } sid) subjectDay[(c.SectionId, c.Day, sid)] = subjectDay.GetValueOrDefault((c.SectionId, c.Day, sid)) + 1;
        }
        foreach (var (section, req) in lessons)
        {
            (DayOfWeek Day, int Period)? pick = null;
            var bestScore = double.MaxValue;
            foreach (var (day, count) in days)
            {
                var sameToday = subjectDay.GetValueOrDefault((section.SectionId, day, req.SubjectId));
                if (sameToday >= rules.MaxSameSubjectPerDay) continue;
                if (req.TeacherId is { } tid && teacherDayLoad.GetValueOrDefault((tid, day)) >= rules.MaxTeacherPeriodsPerDay) continue;
                var filledToday = filledDay.GetValueOrDefault((section.SectionId, day));
                for (var p = 1; p <= count; p++)
                {
                    if (grid.ContainsKey((section.SectionId, day, p))) continue;
                    if (req.TeacherId is { } t && teacherBusy.Contains((t, day, p))) continue;
                    var adjacent = (grid.TryGetValue((section.SectionId, day, p - 1), out var prev) && prev.SubjectId == req.SubjectId)
                                   || (grid.TryGetValue((section.SectionId, day, p + 1), out var next) && next.SubjectId == req.SubjectId);
                    var score = sameToday * 10            // spread over the week
                                + (adjacent ? 6 : 0)        // avoid back-to-back
                                + filledToday * 0.5         // balance the days
                                + p * 0.05                  // fill mornings first
                                + rng.NextDouble() * (attempt == 0 ? 0.01 : 1.5);
                    if (score < bestScore) { bestScore = score; pick = (day, p); }
                }
            }
            if (pick is { } at)
            {
                var cell = new GridCell(section.SectionId, at.Day, at.Period, req.SubjectId, req.TeacherId, null);
                grid[(section.SectionId, at.Day, at.Period)] = cell;
                cells.Add(cell);
                filledDay[(section.SectionId, at.Day)] = filledDay.GetValueOrDefault((section.SectionId, at.Day)) + 1;
                subjectDay[(section.SectionId, at.Day, req.SubjectId)] = subjectDay.GetValueOrDefault((section.SectionId, at.Day, req.SubjectId)) + 1;
                if (req.TeacherId is { } t) { teacherBusy.Add((t, at.Day, at.Period)); teacherDayLoad[(t, at.Day)] = teacherDayLoad.GetValueOrDefault((t, at.Day)) + 1; }
            }
            else
            {
                var u = unplaced.FindIndex(x => x.SectionId == section.SectionId && x.SubjectId == req.SubjectId);
                var reason = req.TeacherId is null ? "no free period left" : "the teacher has no free period that fits";
                if (u >= 0) unplaced[u] = unplaced[u] with { Missing = unplaced[u].Missing + 1 };
                else unplaced.Add(new Unplaced(section.SectionId, req.SubjectId, 1, reason));
            }
        }
        return new GeneratorResult(cells, unplaced);
    }
}
