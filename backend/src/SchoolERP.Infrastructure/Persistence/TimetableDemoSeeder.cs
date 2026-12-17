using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Application.Timetabling;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Infrastructure.Persistence;

/// <summary>
/// Demo timetables. Adds subject teachers so every section's subjects have one, sets the bell schedule (eight periods,
/// recess and lunch; Saturday is a short day of five periods), generates and publishes every section's timetable from
/// 1 April, publishes a revised Class 9 A timetable from 16 November, and arranges cover for a teacher on leave today
/// (one class covered by the demo teacher, one left to arrange) and for an absence last week.
/// </summary>
internal static class TimetableDemoSeeder
{
    private static readonly TimeSpan Ist = TimeSpan.FromHours(5.5);
    private static void At(DateOnly day, int hour = 9) => SystemClock.SeedOverride.Value = DateTime.SpecifyKind(day.ToDateTime(new TimeOnly(hour, 0)) - Ist, DateTimeKind.Utc);

    private static readonly Dictionary<string, string> Speciality = new()
    {
        ["ENG"] = "English", ["HIN"] = "Hindi", ["MATH"] = "Mathematics", ["EVS"] = "Environmental Studies", ["SCI"] = "Science", ["SST"] = "Social Science",
        ["COMP"] = "Computer Science", ["PUN"] = "Punjabi", ["PHY"] = "Physics", ["CHEM"] = "Chemistry", ["BIO"] = "Biology", ["ACC"] = "Accountancy",
        ["ECO"] = "Economics", ["BST"] = "Business Studies",
    };

    private static readonly (string Name, Gender Gender)[] Names =
    [
        ("Pallavi Sharma", Gender.Female), ("Vikram Malhotra", Gender.Male), ("Simran Kaur", Gender.Female), ("Rajesh Bansal", Gender.Male), ("Meenakshi Iyer", Gender.Female),
        ("Arvind Joshi", Gender.Male), ("Ritu Saini", Gender.Female), ("Mandeep Sandhu", Gender.Male), ("Shalini Kapoor", Gender.Female), ("Deepak Chauhan", Gender.Male),
        ("Anjali Thakur", Gender.Female), ("Sanjay Arora", Gender.Male), ("Nisha Bhatia", Gender.Female), ("Kuldeep Rana", Gender.Male), ("Priya Nair", Gender.Female),
        ("Amit Khanna", Gender.Male), ("Jaspreet Gill", Gender.Female), ("Rohit Sethi", Gender.Male), ("Swati Mishra", Gender.Female), ("Manoj Yadav", Gender.Male),
        ("Payal Grover", Gender.Female), ("Naveen Dhillon", Gender.Male), ("Komal Jain", Gender.Female), ("Sunil Pathak", Gender.Male), ("Rekha Bedi", Gender.Female),
        ("Ajay Tiwari", Gender.Male), ("Monika Ahuja", Gender.Female), ("Tarun Bhalla", Gender.Male), ("Geeta Rawat", Gender.Female), ("Harish Goyal", Gender.Male),
        ("Lovepreet Brar", Gender.Female), ("Varun Chopra", Gender.Male), ("Seema Walia", Gender.Female), ("Gaurav Mittal", Gender.Male),
        ("Kiran Bala", Gender.Female), ("Prakash Negi", Gender.Male), ("Divya Luthra", Gender.Female), ("Inderjit Sidhu", Gender.Male),
        ("Usha Rani", Gender.Female), ("Yogesh Kalra", Gender.Male), ("Nidhi Vohra", Gender.Female), ("Suresh Pandey", Gender.Male),
    ];

    public static async Task SeedAsync(ScopeExtensions.SchoolScope scope, CancellationToken ct)
    {
        var db = scope.Get<AppDbContext>();
        var ctx = scope.Get<ExecutionContextOverride>();
        var users = await db.Users.Where(u => u.Email != null).ToDictionaryAsync(u => u.Email!, u => u.Id, ct);
        var session = await db.AcademicSessions.FirstAsync(s => s.IsCurrent, ct);
        var today = DateOnly.FromDateTime(DateTime.UtcNow + Ist);
        try
        {
            ctx.ActAs(users["admin@demo-school.in"]);

            // Bell schedule: the default eight periods; Saturday is a short day.
            At(new DateOnly(2026, 3, 25));
            var settings = scope.Get<TimetableSettingsService>();
            await settings.SaveAsync(TimetableSettings.Default with
            {
                ShortDays = [DayOfWeek.Saturday],
                ShortDaySlots =
                [
                    new("Period 1", new(8, 0), new(8, 40), false), new("Period 2", new(8, 40), new(9, 20), false), new("Period 3", new(9, 20), new(10, 0), false),
                    new("Recess", new(10, 0), new(10, 15), true), new("Period 4", new(10, 15), new(10, 55), false), new("Period 5", new(10, 55), new(11, 35), false),
                ]
            }, ct);

            // Generate every section, then publish from the first day of the session.
            var timetables = scope.Get<TimetableService>();
            At(new DateOnly(2026, 3, 28));
            await timetables.GenerateAsync(new GenerateRequest(null, false, session.StartDate), ct);
            var sectionIds = await db.Sections.Where(s => s.AcademicSessionId == session.Id).OrderBy(s => s.Class.DisplayOrder).ThenBy(s => s.Name).Select(s => s.Id).ToListAsync(ct);
            foreach (var id in sectionIds)
            {
                db.ChangeTracker.Clear();
                await timetables.PublishAsync(id, new PublishRequest(session.StartDate), ct);
            }

            // A revised timetable for Class 9 A from 16 November: two Monday periods swapped where both teachers are free.
            await RevisionAsync(scope, timetables, session, new DateOnly(2026, 11, 16), ct);

            // Cover: a teacher on leave today (or the next working day) and an absence last week.
            await CoverAsync(scope, ctx, users, session, today, ct);
        }
        finally
        {
            SystemClock.SeedOverride.Value = null;
            ctx.ActAs(null);
        }
    }

    /// <summary>Subject teachers for every section and subject that has none yet (about 30 periods a week each); pre-primary sections get one teacher each.</summary>
    public static async Task TeachersAsync(AppDbContext db, CancellationToken ct)
    {
        var session = await db.AcademicSessions.FirstAsync(s => s.IsCurrent, ct);
        var sections = await db.Sections.Where(s => s.AcademicSessionId == session.Id).Select(s => new { s.Id, s.ClassId, Class = s.Class.Name, s.Class.DisplayOrder, s.Name })
            .OrderBy(s => s.DisplayOrder).ThenBy(s => s.Name).ToListAsync(ct);
        var classSubjects = await db.ClassSubjects.Where(c => c.AcademicSessionId == session.Id).Select(c => new { c.ClassId, c.SubjectId, c.Subject.Code, c.PeriodsPerWeek }).ToListAsync(ct);
        var assigned = await db.TeacherAssignments.Where(a => a.AcademicSessionId == session.Id).Select(a => new { a.SectionId, a.SubjectId }).ToListAsync(ct);
        var existing = await db.Teachers.ToListAsync(ct);
        var seq = await db.NumberSequences.FirstAsync(n => n.Key == "employee", ct);
        var nameIndex = 0;
        Teacher NewTeacher(string spec, string designation)
        {
            var (name, gender) = Names[nameIndex % Names.Length];
            var t = new Teacher
            {
                EmployeeCode = $"EMP{seq.NextValue++:0000}", FullName = name, Gender = gender, Mobile = $"+919811002{nameIndex:000}", JoiningDate = new(2016 + nameIndex % 9, 4, 1),
                Designation = designation, Qualification = designation == "PGT" ? "M.A./M.Sc., B.Ed." : "B.Ed.", Specialization = spec
            };
            nameIndex++;
            db.Teachers.Add(t);
            return t;
        }
        void Assign(Teacher t, Guid sectionId, Guid subjectId) =>
            db.TeacherAssignments.Add(new TeacherAssignment { TeacherId = t.Id, SectionId = sectionId, SubjectId = subjectId, AcademicSessionId = session.Id });

        // Pre-primary: the existing pre-primary teacher takes Nursery; LKG and UKG get their own.
        var prePrimary = sections.Where(s => s.DisplayOrder <= 3).ToList();
        var kavita = existing.FirstOrDefault(t => t.Specialization == "Pre-primary");
        for (var i = 0; i < prePrimary.Count; i++)
        {
            var s = prePrimary[i];
            var t = i == 0 && kavita is not null ? kavita : NewTeacher("Pre-primary", "PRT");
            foreach (var cs in classSubjects.Where(c => c.ClassId == s.ClassId && !assigned.Any(a => a.SectionId == s.Id && a.SubjectId == c.SubjectId))) Assign(t, s.Id, cs.SubjectId);
        }

        // Everyone else: subject teachers, grouped by stage, filled up to about 30 periods a week.
        foreach (var stage in new[] { (From: 4, To: 8, Desig: "PRT"), (From: 9, To: 13, Desig: "TGT"), (From: 14, To: 15, Desig: "PGT") })
        {
            var stageSections = sections.Where(s => s.DisplayOrder >= stage.From && s.DisplayOrder <= stage.To).ToList();
            foreach (var code in classSubjects.Where(c => stageSections.Any(s => s.ClassId == c.ClassId)).Select(c => c.Code).Distinct().OrderBy(c => c))
            {
                Teacher? current = null; var load = 0;
                foreach (var s in stageSections)
                {
                    var cs = classSubjects.FirstOrDefault(c => c.ClassId == s.ClassId && c.Code == code);
                    if (cs is null || assigned.Any(a => a.SectionId == s.Id && a.SubjectId == cs.SubjectId)) continue;
                    if (current is null || load + cs.PeriodsPerWeek > 30) { current = NewTeacher(Speciality[code], stage.Desig); load = 0; }
                    Assign(current, s.Id, cs.SubjectId);
                    load += cs.PeriodsPerWeek;
                }
            }
        }
        await db.SaveChangesAsync(ct);
    }

    private static async Task RevisionAsync(ScopeExtensions.SchoolScope scope, TimetableService timetables, AcademicSession session, DateOnly from, CancellationToken ct)
    {
        var db = scope.Get<AppDbContext>();
        var sectionId = await db.Sections.Where(s => s.AcademicSessionId == session.Id && s.Class.Name == "Class 9" && s.Name == "A").Select(s => s.Id).FirstOrDefaultAsync(ct);
        if (sectionId == Guid.Empty) return;
        At(from.AddDays(-4));
        db.ChangeTracker.Clear();
        var draft = await timetables.NewDraftAsync(sectionId, new NewDraftRequest("current", null, from), ct);
        var cells = draft.Cells.Select(c => new CellInput(c.Day, c.Period, c.SubjectId, c.TeacherId, c.Room)).ToList();

        // Swap two Monday periods whose teachers are free at the other's time.
        var others = await db.TimetablePeriods.AsNoTracking().Where(p => p.Timetable.IsPublished && p.Timetable.SectionId != sectionId && p.TeacherId != null && p.Day == DayOfWeek.Monday)
            .Select(p => new { p.TeacherId, p.PeriodNumber }).ToListAsync(ct);
        bool Free(Guid? t, int period) => t is null || !others.Any(o => o.TeacherId == t && o.PeriodNumber == period);
        var monday = cells.Where(c => c.Day == DayOfWeek.Monday).OrderBy(c => c.Period).ToList();
        foreach (var a in monday)
            foreach (var b in monday.Where(b => b.Period > a.Period && b.SubjectId != a.SubjectId))
                if (Free(a.TeacherId, b.Period) && Free(b.TeacherId, a.Period))
                {
                    cells.Remove(a); cells.Remove(b);
                    cells.Add(a with { Period = b.Period }); cells.Add(b with { Period = a.Period });
                    db.ChangeTracker.Clear();
                    await timetables.SaveDraftAsync(sectionId, new SaveDraftRequest(from, "Monday periods swapped for the new Science lab slot", cells), ct);
                    db.ChangeTracker.Clear();
                    await timetables.PublishAsync(sectionId, new PublishRequest(from), ct);
                    return;
                }
        await timetables.DiscardDraftAsync(sectionId, ct);
    }

    private static async Task CoverAsync(ScopeExtensions.SchoolScope scope, ExecutionContextOverride ctx, Dictionary<string, Guid> users, AcademicSession session, DateOnly today, CancellationToken ct)
    {
        var db = scope.Get<AppDbContext>();
        var calendar = scope.Get<Application.Attendance.AttendanceCalendar>();
        At(today);
        var range = await calendar.RangeAsync(today.AddDays(-10), today.AddDays(14), ct);
        var day = range.Dates().FirstOrDefault(d => d >= today && range.IsWorkingDay(d));
        var lastWeek = range.Dates().LastOrDefault(d => d <= today.AddDays(-5) && range.IsWorkingDay(d));
        if (day == default || day > session.EndDate) return;
        var types = await db.LeaveTypes.ToDictionaryAsync(t => t.Code, ct);
        var principal = users["principal@demo-school.in"];
        ctx.ActAs(principal);
        var subs = scope.Get<SubstitutionService>();
        var demoTeacher = await db.Teachers.Where(t => t.Email == "teacher@demo-school.in").Select(t => t.Id).FirstAsync(ct);

        async Task<Guid?> AwayTeacherAsync(DateOnly d, string reason, Guid exclude)
        {
            // A subject teacher (no login) with at least four periods that day.
            var versions = await db.Timetables.Where(t => t.IsPublished && t.EffectiveFrom <= d && (t.EffectiveTo == null || t.EffectiveTo >= d)).Select(t => t.Id).ToListAsync(ct);
            var busiest = await db.TimetablePeriods.Where(p => versions.Contains(p.TimetableId) && p.Day == d.DayOfWeek && p.TeacherId != null && p.TeacherId != exclude && p.PeriodNumber <= 5)
                .GroupBy(p => p.TeacherId).Select(g => new { g.Key, Count = g.Count() }).Where(x => x.Count >= 3).OrderByDescending(x => x.Count).Select(x => x.Key).FirstOrDefaultAsync(ct);
            if (busiest is not { } t) return null;
            var userId = await db.Teachers.Where(x => x.Id == t).Select(x => x.UserId).FirstOrDefaultAsync(ct);
            db.EmployeeLeaves.Add(new EmployeeLeave { EmployeeId = t, EmployeeType = EmployeeType.Teacher, LeaveTypeId = types["CL"].Id, AcademicSessionId = session.Id,
                FromDate = d, ToDate = d, Days = 1, Reason = reason, Status = LeaveStatus.Approved, AppliedByUserId = userId ?? principal, ReviewedBy = principal, ReviewedAt = DateTime.UtcNow.AddDays(-2) });
            await db.SaveChangesAsync(ct);
            return t;
        }

        // Last week: an absence, every period covered.
        if (lastWeek != default && lastWeek >= session.StartDate)
        {
            At(lastWeek, 7);
            if (await AwayTeacherAsync(lastWeek, "Fever", demoTeacher) is { } away)
                foreach (var need in (await subs.DayViewAsync(lastWeek, ct)).Absent.Where(a => a.TeacherId == away).SelectMany(a => a.Periods))
                {
                    var free = await subs.FreeTeachersAsync(need.TimetablePeriodId, lastWeek, ct);
                    if (free.Count > 0) { db.ChangeTracker.Clear(); await subs.AssignAsync(new AssignSubstituteRequest(need.TimetablePeriodId, lastWeek, free[0].TeacherId, "Teacher on leave"), ct); }
                }
        }

        // Today: the demo teacher covers one class; the next is covered by the best free teacher; the rest are left to arrange.
        At(day, 7);
        if (await AwayTeacherAsync(day, "Family function", demoTeacher) is { } todayAway)
        {
            var needs = (await subs.DayViewAsync(day, ct)).Absent.Where(a => a.TeacherId == todayAway).SelectMany(a => a.Periods).ToList();
            var demoCovered = false; var covered = 0;
            foreach (var need in needs)
            {
                if (covered >= 2) break;
                var free = await subs.FreeTeachersAsync(need.TimetablePeriodId, day, ct);
                var pick = !demoCovered && free.Any(f => f.TeacherId == demoTeacher) ? demoTeacher : free.FirstOrDefault(f => f.TeacherId != demoTeacher)?.TeacherId;
                if (pick is not { } p) continue;
                db.ChangeTracker.Clear();
                await subs.AssignAsync(new AssignSubstituteRequest(need.TimetablePeriodId, day, p, "Teacher on leave"), ct);
                demoCovered |= p == demoTeacher; covered++;
            }
        }
    }
}
