using SchoolERP.Application.Timetabling;

namespace SchoolERP.Tests;

public class TimetableMathTests
{
    private static readonly DayOfWeek[] Week = [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday];

    [Fact]
    public void Periods_are_numbered_in_time_order_skipping_breaks()
    {
        var p = TimetableMath.Periods(TimetableSettings.Default.Slots.Reverse().ToList());
        Assert.Equal(8, p.Count);
        Assert.Equal(Enumerable.Range(1, 8), p.Select(x => x.Number));
        Assert.Equal(new TimeOnly(8, 0), p[0].Start);
        Assert.Equal(new TimeOnly(10, 15), p[3].Start);      // after recess
        Assert.Equal(new TimeOnly(12, 40), p[6].Start);      // after lunch
    }

    [Fact]
    public void Bell_schedule_validation_catches_overlaps_reversed_times_and_no_periods()
    {
        Assert.Empty(TimetableMath.Validate(TimetableSettings.Default.Slots, "bell schedule"));
        var overlap = new List<BellSlot> { new("P1", new(8, 0), new(8, 45), false), new("P2", new(8, 40), new(9, 20), false) };
        Assert.Contains(TimetableMath.Validate(overlap, "bell schedule"), e => e.Contains("overlap"));
        Assert.Contains(TimetableMath.Validate([new("P1", new(9, 0), new(8, 0), false)], "bell schedule"), e => e.Contains("end after"));
        Assert.Contains(TimetableMath.Validate([new("Lunch", new(12, 0), new(12, 30), true)], "bell schedule"), e => e.Contains("at least one period"));
    }

    [Fact]
    public void Clashes_find_the_same_teacher_or_room_in_two_sections_only()
    {
        Guid a = Guid.NewGuid(), b = Guid.NewGuid(), t1 = Guid.NewGuid(), t2 = Guid.NewGuid(), s = Guid.NewGuid();
        var mine = new[] { new GridCell(a, DayOfWeek.Monday, 1, s, t1, "LAB-1"), new GridCell(a, DayOfWeek.Monday, 2, s, t2, null) };
        var others = new[] { new GridCell(b, DayOfWeek.Monday, 1, s, t1, null), new GridCell(b, DayOfWeek.Monday, 2, s, null, " lab-1 "),
                             new GridCell(a, DayOfWeek.Monday, 2, s, t2, null), new GridCell(b, DayOfWeek.Tuesday, 1, s, t1, "LAB-1") };
        var clashes = TimetableMath.Clashes(mine, others);
        var teacher = Assert.Single(clashes, c => c.Kind == "teacher");
        Assert.Equal((DayOfWeek.Monday, 1, t1, b), (teacher.Day, teacher.Period, teacher.TeacherId!.Value, teacher.OtherSectionId));
        Assert.DoesNotContain(clashes, c => c.Kind == "room");     // room LAB-1 is used by b at period 2, ours is period 1
        var roomClash = TimetableMath.Clashes([new GridCell(a, DayOfWeek.Monday, 2, s, null, "Lab-1")], others);
        Assert.Single(roomClash, c => c.Kind == "room");            // rooms compare without case or spaces
    }

    private static IReadOnlyList<(DayOfWeek, int)> Days(int periods, int saturday) => Week.Select(d => (d, d == DayOfWeek.Saturday ? saturday : periods)).ToList();

    [Fact]
    public void Generator_places_every_period_without_clashes_or_crowding()
    {
        // Three sections sharing teachers: maths and English teachers teach all three.
        Guid maths = Guid.NewGuid(), eng = Guid.NewGuid(), sci = Guid.NewGuid(), hin = Guid.NewGuid();
        Guid tm = Guid.NewGuid(), te = Guid.NewGuid();
        var sections = Enumerable.Range(0, 3).Select(_ => new SectionPlanInput(Guid.NewGuid(),
        [
            new Requirement(maths, tm, 6), new Requirement(eng, te, 6), new Requirement(sci, Guid.NewGuid(), 5), new Requirement(hin, Guid.NewGuid(), 5)
        ], [])).ToList();
        var r = TimetableMath.Generate(Days(8, 5), sections, new HashSet<(Guid, DayOfWeek, int)>(), new GeneratorRules(MaxSameSubjectPerDay: 2, MaxTeacherPeriodsPerDay: 6));
        Assert.Empty(r.Unplaced);
        Assert.Equal(3 * 22, r.Cells.Count);
        foreach (var s in sections)
        {
            var mine = r.Cells.Where(c => c.SectionId == s.SectionId).ToList();
            Assert.Equal(mine.Count, mine.Select(c => (c.Day, c.Period)).Distinct().Count());              // one subject per slot
            Assert.All(TimetableMath.Planned(mine), kv => Assert.Equal(s.Requirements.Single(q => q.SubjectId == kv.Key).PeriodsPerWeek, kv.Value));
            Assert.True(mine.GroupBy(c => (c.Day, c.SubjectId)).All(g => g.Count() <= 2));                 // at most twice a day
            Assert.True(mine.All(c => c.Day != DayOfWeek.Saturday || c.Period <= 5));                        // short Saturday
        }
        Assert.True(r.Cells.Where(c => c.TeacherId != null).GroupBy(c => (c.TeacherId, c.Day, c.Period)).All(g => g.Count() == 1));   // no teacher clash
        Assert.True(r.Cells.Where(c => c.TeacherId == tm).GroupBy(c => c.Day).All(g => g.Count() <= 6));                              // daily cap
        // Same input, same result.
        var again = TimetableMath.Generate(Days(8, 5), sections, new HashSet<(Guid, DayOfWeek, int)>(), new GeneratorRules(MaxSameSubjectPerDay: 2, MaxTeacherPeriodsPerDay: 6));
        Assert.Equal(r.Cells.OrderBy(c => c.SectionId).ThenBy(c => c.Day).ThenBy(c => c.Period), again.Cells.OrderBy(c => c.SectionId).ThenBy(c => c.Day).ThenBy(c => c.Period));
    }

    [Fact]
    public void Generator_respects_busy_teachers_and_fixed_cells_and_reports_what_does_not_fit()
    {
        Guid sec = Guid.NewGuid(), subj = Guid.NewGuid(), other = Guid.NewGuid(), t = Guid.NewGuid();
        // The teacher is busy elsewhere in every period except period 1 (the daily cap is raised so those periods don't fill it).
        var busy = new HashSet<(Guid, DayOfWeek, int)>(Week.SelectMany(d => Enumerable.Range(2, 7).Select(p => (t, d, p))));
        var fixedCell = new GridCell(sec, DayOfWeek.Monday, 1, other, null, "R1");
        var r = TimetableMath.Generate(Days(8, 8), [new SectionPlanInput(sec, [new Requirement(subj, t, 8), new Requirement(other, null, 1)], [fixedCell])], busy, new GeneratorRules(MaxTeacherPeriodsPerDay: 12));
        Assert.Contains(fixedCell, r.Cells);                                                // kept as it was
        Assert.All(r.Cells.Where(c => c.TeacherId == t), c => Assert.Equal(1, c.Period));
        Assert.Equal(5, r.Cells.Count(c => c.SubjectId == subj));                            // Monday P1 is taken by the fixed cell
        var u = Assert.Single(r.Unplaced);
        Assert.Equal((subj, 3), (u.SubjectId, u.Missing));
        Assert.DoesNotContain(r.Cells, c => c.SubjectId == other && c != fixedCell);         // already has its one period
    }

    [Fact]
    public void Generator_spreads_a_subject_over_the_week()
    {
        Guid sec = Guid.NewGuid(), s = Guid.NewGuid();
        var r = TimetableMath.Generate(Days(8, 5), [new SectionPlanInput(sec, [new Requirement(s, Guid.NewGuid(), 6)], [])], new HashSet<(Guid, DayOfWeek, int)>());
        Assert.Equal(6, r.Cells.Select(c => c.Day).Distinct().Count());                     // once a day before twice on any day
    }
}
