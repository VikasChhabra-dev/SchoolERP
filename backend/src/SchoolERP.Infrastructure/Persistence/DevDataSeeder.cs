using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SchoolERP.Application.Common;
using SchoolERP.Application.Identity;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Infrastructure.Persistence;

/// <summary>
/// Creates the platform Super Admin and an optional demo school with one user per role.
/// Driven by the "Seed" config section; enabled only in Development by default. Idempotent.
/// </summary>
public sealed class DevDataSeeder(
    AppDbContext db, IConfiguration config, ExecutionContextOverride context, IPasswordHasherService passwords,
    SchoolService schools, ILogger<DevDataSeeder> logger, IServiceProvider services)
{
    public async Task SeedAsync(CancellationToken ct)
    {
        var seed = config.GetSection("Seed");
        if (!seed.GetValue<bool>("Enabled")) return;
        context.RunAsSystem();

        var saEmail = seed["SuperAdminEmail"];
        var saPassword = seed["SuperAdminPassword"];
        if (!string.IsNullOrWhiteSpace(saEmail) && !string.IsNullOrWhiteSpace(saPassword))
        {
            var norm = Identifiers.NormalizeEmail(saEmail);
            if (!await db.Users.IgnoreQueryFilters().AnyAsync(u => u.IsPlatformAdmin && u.NormalizedEmail == norm, ct))
            {
                db.Users.Add(new User
                {
                    IsPlatformAdmin = true, FullName = "Platform Super Admin", Email = saEmail, NormalizedEmail = norm,
                    PasswordHash = passwords.Hash(saPassword), EmailVerified = true
                });
                await db.SaveChangesAsync(ct);
                logger.LogInformation("Seeded platform super admin {Email}", saEmail);
            }
        }

        if (!seed.GetValue<bool>("DemoSchool")) return;
        const string code = "DEMO";
        if (await db.Schools.IgnoreQueryFilters().AnyAsync(s => s.Code == code, ct)) return;

        var demoPassword = seed["DemoPassword"] ?? throw new InvalidOperationException("Seed:DemoPassword is required for the demo school.");
        var created = await schools.CreateAsync(new CreateSchoolRequest(
            code, "Demo Public School", Board.CBSE, "Sector 20", null, "Zirakpur", "Punjab", "140603",
            "+911762000000", "office@demo-school.in", "CBSE/0000",
            "Demo School Admin", "admin@demo-school.in", "9000000001", demoPassword), ct);

        // Second scope so the school id can be set as tenant for the role users.
        using var scope = services.CreateScopeForSchool(created.School.Id);
        var users = scope.Get<UserService>();
        var scopedDb = scope.Get<AppDbContext>();
        var roles = await scopedDb.Roles.Where(r => r.SystemRole != null).ToDictionaryAsync(r => r.SystemRole!.Value, ct);

        var demoUsers = new (SystemRole role, string name, string email, string mobile)[]
        {
            (SystemRole.Principal, "Demo Principal", "principal@demo-school.in", "9000000002"),
            (SystemRole.Accountant, "Demo Accountant", "accounts@demo-school.in", "9000000003"),
            (SystemRole.Cashier, "Demo Cashier", "cashier@demo-school.in", "9000000004"),
            (SystemRole.Teacher, "Demo Teacher", "teacher@demo-school.in", "9000000005"),
            (SystemRole.Parent, "Demo Parent", "parent@demo-school.in", "9000000006"),
            (SystemRole.Student, "Demo Student", "student@demo-school.in", "9000000007"),
            (SystemRole.Librarian, "Demo Librarian", "library@demo-school.in", "9000000008"),
            (SystemRole.TransportManager, "Demo Transport Manager", "transport@demo-school.in", "9000000009"),
        };
        foreach (var (role, name, email, mobile) in demoUsers)
            await users.CreateAsync(new CreateUserRequest(name, email, mobile, [roles[role].Id], demoPassword, "en"), ct);

        await SeedAcademicStructureAsync(scopedDb, ct);
        await SeedPeopleAsync(scopedDb, ct);
        await SeedAttendanceAsync(scopedDb, ct);
        await SeedHomeworkAsync(scopedDb, ct);
        await SeedExamsAsync(scopedDb, ct);
        await TimetableDemoSeeder.TeachersAsync(scopedDb, ct);    // before payroll, so the new teachers are paid too
        await FeeDemoSeeder.SeedAsync(scope, ct);
        await TimetableDemoSeeder.SeedAsync(scope, ct);
        await CommunicationDemoSeeder.SeedAsync(scope, ct);
        await LibraryDemoSeeder.SeedAsync(scope, ct);
        await AdmissionDemoSeeder.SeedAsync(scope, services, ct);
        await TransportDemoSeeder.LastSeenAsync(scope, ct);
        logger.LogInformation("Seeded demo school {Code} with {Count} users and academic structure", code, demoUsers.Length + 1);
    }

    /// <summary>
    /// Teachers (with assignments), staff, ~120 students with parents. The demo Teacher, Parent and Student logins are
    /// linked to real records so relationship scoping can be tried: the parent has two children (siblings),
    /// the teacher teaches Class 6 A/B and is class teacher of 6 A.
    /// </summary>
    private static async Task SeedPeopleAsync(AppDbContext db, CancellationToken ct)
    {
        var session = await db.AcademicSessions.FirstAsync(s => s.IsCurrent, ct);
        var users = await db.Users.Where(u => u.Email != null).ToDictionaryAsync(u => u.Email!, ct);
        var sections = await db.Sections.Include(s => s.Class).Where(s => s.AcademicSessionId == session.Id).ToListAsync(ct);
        var subjects = await db.Subjects.ToDictionaryAsync(s => s.Code, ct);
        Section Sec(string cls, string name) => sections.Single(s => s.Class.Name == cls && s.Name == name);

        // ---- Teachers & staff ----
        var teacherSpecs = new (string name, Gender g, string spec, string mobile, string? email)[]
        {
            ("Demo Teacher", Gender.Female, "Mathematics", "9000000005", "teacher@demo-school.in"),
            ("Ramesh Kumar", Gender.Male, "English", "9811000101", null), ("Sunita Verma", Gender.Female, "Hindi", "9811000102", null),
            ("Harpreet Kaur", Gender.Female, "Science", "9811000103", null), ("Anil Mehta", Gender.Male, "Social Science", "9811000104", null),
            ("Neha Gupta", Gender.Female, "Computer Science", "9811000105", null), ("Gurpreet Singh", Gender.Male, "Punjabi", "9811000106", null),
            ("Kavita Rani", Gender.Female, "Pre-primary", "9811000107", null),
        };
        var teachers = new List<Teacher>();
        var n = 1;
        foreach (var (name, g, spec, mobile, email) in teacherSpecs)
        {
            var t = new Teacher
            {
                EmployeeCode = $"EMP{n++:0000}", FullName = name, Gender = g, Mobile = $"+91{mobile}", Email = email, JoiningDate = new(2019 + n % 5, 4, 1),
                Designation = spec == "Pre-primary" ? "PRT" : "TGT", Qualification = "B.Ed.", Specialization = spec,
                UserId = email is not null && users.TryGetValue(email, out var u) ? u.Id : null
            };
            teachers.Add(t);
        }
        db.Teachers.AddRange(teachers);
        foreach (var (name, dept, mobile, email) in new[] { ("Demo Accountant", "Accounts", "9000000003", "accounts@demo-school.in"),
                     ("Demo Cashier", "Accounts", "9000000004", "cashier@demo-school.in"), ("Demo Librarian", "Library", "9000000008", "library@demo-school.in"),
                     ("Demo Transport Manager", "Transport", "9000000009", "transport@demo-school.in") })
            db.Staff.Add(new Staff { EmployeeCode = $"EMP{n++:0000}", FullName = name, Gender = Gender.Male, Mobile = $"+91{mobile}", Email = email,
                JoiningDate = new(2021, 4, 1), Designation = dept == "Accounts" ? "Accounts Officer" : dept, Department = dept, UserId = users[email].Id });
        db.NumberSequences.Add(new NumberSequence { Key = "employee", NextValue = n });

        var bySpec = teachers.ToDictionary(t => t.Specialization!);
        void Assign(string spec, string subject, Section s) =>
            db.TeacherAssignments.Add(new TeacherAssignment { TeacherId = bySpec[spec].Id, SectionId = s.Id, SubjectId = subjects[subject].Id, AcademicSessionId = session.Id });
        foreach (var s in new[] { Sec("Class 6", "A"), Sec("Class 6", "B") })
        {
            Assign("Mathematics", "MATH", s); Assign("English", "ENG", s); Assign("Hindi", "HIN", s);
            Assign("Computer Science", "COMP", s); Assign("Punjabi", "PUN", s);
        }
        foreach (var s in new[] { Sec("Class 10", "A"), Sec("Class 10", "B") })
        {
            Assign("Science", "SCI", s); Assign("Social Science", "SST", s); Assign("English", "ENG", s);
        }
        Sec("Class 6", "A").ClassTeacherId = bySpec["Mathematics"].Id;
        Sec("Class 6", "B").ClassTeacherId = bySpec["English"].Id;
        Sec("Class 10", "A").ClassTeacherId = bySpec["Science"].Id;
        Sec("Nursery", "A").ClassTeacherId = bySpec["Pre-primary"].Id;

        // ---- Students & parents ----
        string[] boys = ["Aarav", "Vivaan", "Arjun", "Kabir", "Reyansh", "Ishaan", "Ayaan", "Dhruv", "Harjot", "Rohan", "Karan", "Yuvraj", "Aditya", "Manav", "Sahil"];
        string[] girls = ["Ananya", "Diya", "Saanvi", "Myra", "Aadhya", "Kiara", "Simran", "Navya", "Ira", "Jasleen", "Riya", "Tanvi", "Prisha", "Meher", "Avni"];
        string[] surnames = ["Sharma", "Gill", "Verma", "Sidhu", "Gupta", "Bansal", "Malhotra", "Kapoor", "Sandhu", "Arora", "Chopra", "Bedi", "Saini", "Jindal", "Grewal"];
        var plan = new (string cls, string sec, int count, int birthYear)[]
        {
            ("Nursery", "A", 12, 2022), ("Class 2", "A", 15, 2018), ("Class 6", "A", 18, 2014), ("Class 6", "B", 16, 2014),
            ("Class 10", "A", 20, 2010), ("Class 10", "B", 18, 2010), ("Class 12", "A", 14, 2008)
        };

        var parentUser = users["parent@demo-school.in"];
        var studentUser = users["student@demo-school.in"];
        var demoParent = new Parent { FullName = "Demo Parent", Mobile = "+919000000006", Email = "parent@demo-school.in", Occupation = "Business", UserId = parentUser.Id };
        db.Parents.Add(demoParent);

        var seq = 1;
        var rnd = new Random(2026);
        foreach (var (cls, secName, count, year) in plan)
        {
            var section = Sec(cls, secName);
            for (var i = 0; i < count; i++)
            {
                var girl = rnd.Next(2) == 0;
                var surname = surnames[rnd.Next(surnames.Length)];
                var s = new Student
                {
                    AdmissionNumber = $"2026/{seq++:0000}", AdmissionDate = new(2026, 4, 1), FirstName = girl ? girls[rnd.Next(girls.Length)] : boys[rnd.Next(boys.Length)],
                    LastName = surname, Gender = girl ? Gender.Female : Gender.Male, DateOfBirth = new(year, rnd.Next(1, 13), rnd.Next(1, 28)),
                    BloodGroup = new[] { "A+", "B+", "O+", "AB+", "B-", "O-" }[rnd.Next(6)], Address = $"House {rnd.Next(1, 400)}, Sector {rnd.Next(1, 30)}, Zirakpur"
                };
                // The demo family: first student of Class 6 A and of Class 2 A are siblings of the demo parent.
                var isDemoChild = i == 0 && (cls, secName) is ("Class 6", "A") or ("Class 2", "A");
                if (isDemoChild) { s.LastName = "Parent"; s.FirstName = cls == "Class 6" ? "Aarav" : "Diya"; s.Gender = cls == "Class 6" ? Gender.Male : Gender.Female; }
                if (i == 0 && (cls, secName) is ("Class 6", "A")) s.UserId = studentUser.Id;   // demo student login = Aarav
                db.Students.Add(s);
                db.StudentEnrollments.Add(new StudentEnrollment { StudentId = s.Id, AcademicSessionId = session.Id, SectionId = section.Id,
                    RollNumber = i + 1, EnrolledOn = session.StartDate, IsCurrent = true });

                if (isDemoChild)
                {
                    db.ParentStudentMappings.Add(new ParentStudentMapping { ParentId = demoParent.Id, StudentId = s.Id, Relationship = "Father", IsPrimaryContact = true, CanPayFees = true });
                    continue;
                }
                var father = new Parent { FullName = $"{(rnd.Next(2) == 0 ? "Rajesh" : "Manpreet")} {surname}", Mobile = $"+9198{seq:00000000}", Occupation = "Service" };
                var mother = new Parent { FullName = $"{(rnd.Next(2) == 0 ? "Pooja" : "Harleen")} {surname}", Mobile = $"+9197{seq:00000000}" };
                db.Parents.AddRange(father, mother);
                db.ParentStudentMappings.Add(new ParentStudentMapping { ParentId = father.Id, StudentId = s.Id, Relationship = "Father", IsPrimaryContact = true, CanPayFees = true });
                db.ParentStudentMappings.Add(new ParentStudentMapping { ParentId = mother.Id, StudentId = s.Id, Relationship = "Mother", CanPayFees = true });
            }
        }
        db.NumberSequences.Add(new NumberSequence { Key = "admission:2026", NextValue = seq });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>A realistic CBSE school year so the admin screens show real data.</summary>
    /// <summary>
    /// Attendance history for the last 40 working days (not today, so today's registers can be tried), a few pupils with
    /// low attendance, student leave (one approved in the past, one pending), and staff attendance and leave.
    /// </summary>
    private static async Task SeedAttendanceAsync(AppDbContext db, CancellationToken ct)
    {
        var session = await db.AcademicSessions.FirstAsync(s => s.IsCurrent, ct);
        var ist = TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata");
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, ist));
        var holidays = await db.Holidays.Select(h => new { h.FromDate, h.ToDate }).ToListAsync(ct);
        bool Working(DateOnly d) => d.DayOfWeek != DayOfWeek.Sunday && !holidays.Any(h => h.FromDate <= d && h.ToDate >= d);
        var dates = new List<DateOnly>();
        for (var d = today.AddDays(-1); dates.Count < 40 && d >= session.StartDate; d = d.AddDays(-1)) if (Working(d)) dates.Add(d);
        dates.Reverse();
        DateOnly NextWorking(DateOnly from) { var d = from.AddDays(1); while (!Working(d)) d = d.AddDays(1); return d; }

        var admin = await db.Users.FirstAsync(u => u.Email == "admin@demo-school.in", ct);
        var parentUser = await db.Users.FirstAsync(u => u.Email == "parent@demo-school.in", ct);
        var sections = await db.Sections.Where(x => x.AcademicSessionId == session.Id).Select(x => new
        {
            x.Id, ClassTeacherUser = db.Teachers.Where(t => t.Id == x.ClassTeacherId).Select(t => t.UserId).FirstOrDefault()
        }).ToListAsync(ct);
        var enrollments = await db.StudentEnrollments.Where(e => e.AcademicSessionId == session.Id)
            .Select(e => new { e.StudentId, e.SectionId, e.RollNumber, e.Student.FirstName, e.Student.LastName }).ToListAsync(ct);
        var aarav = enrollments.First(e => e is { FirstName: "Aarav", LastName: "Parent" });
        var diya = enrollments.First(e => e is { FirstName: "Diya", LastName: "Parent" });

        // Aarav's approved leave: two working days about three weeks ago.
        var leaveFrom = dates.Count > 15 ? dates[^15] : dates.First();
        var leaveTo = dates.Count > 14 ? dates[^14] : leaveFrom;
        var rnd = new Random(606);
        foreach (var sec in sections)
        {
            var pupils = enrollments.Where(e => e.SectionId == sec.Id).ToList();
            if (pupils.Count == 0) continue;
            var marker = sec.ClassTeacherUser ?? admin.Id;
            foreach (var d in dates)
            {
                db.AttendanceRegisters.Add(new AttendanceRegister { SectionId = sec.Id, AcademicSessionId = session.Id, Date = d, PeriodNumber = 0,
                    MarkedByUserId = marker, MarkedAt = TimeZoneInfo.ConvertTimeToUtc(d.ToDateTime(new TimeOnly(8, 40)), ist) });
                foreach (var p in pupils)
                {
                    var chronic = p.RollNumber is 4 or 11;                      // two pupils per section below 75%
                    var roll = rnd.NextDouble();
                    var status = p.StudentId == aarav.StudentId && d >= leaveFrom && d <= leaveTo ? AttendanceStatus.Leave
                        : chronic ? (roll < 0.33 ? AttendanceStatus.Absent : roll < 0.38 ? AttendanceStatus.Late : AttendanceStatus.Present)
                        : roll < 0.04 ? AttendanceStatus.Absent : roll < 0.08 ? AttendanceStatus.Late : roll < 0.09 ? AttendanceStatus.HalfDay : AttendanceStatus.Present;
                    db.StudentAttendance.Add(new StudentAttendance { StudentId = p.StudentId, SectionId = sec.Id, AcademicSessionId = session.Id, Date = d,
                        Status = status, ArrivalTime = status == AttendanceStatus.Late ? new TimeOnly(8, 20).AddMinutes(rnd.Next(25)) : null, MarkedByUserId = marker });
                }
            }
        }
        var classTeacher6A = sections.First(x => x.Id == aarav.SectionId).ClassTeacherUser ?? admin.Id;
        db.LeaveApplications.Add(new LeaveApplication { StudentId = aarav.StudentId, AppliedByUserId = parentUser.Id, FromDate = leaveFrom, ToDate = leaveTo,
            Reason = "Family function in Ludhiana", Status = LeaveStatus.Approved, ReviewedBy = classTeacher6A, ReviewedAt = DateTime.UtcNow.AddDays(-25) });
        var diyaDay = NextWorking(today);
        db.LeaveApplications.Add(new LeaveApplication { StudentId = diya.StudentId, AppliedByUserId = parentUser.Id, FromDate = diyaDay, ToDate = diyaDay,
            Reason = "Doctor's appointment" });

        // Staff
        var types = await db.LeaveTypes.ToDictionaryAsync(t => t.Code, ct);
        var teachers = await db.Teachers.Select(t => new { t.Id, t.UserId, t.Email }).ToListAsync(ct);
        var staff = await db.Staff.Select(t => new { t.Id, t.UserId, t.Email }).ToListAsync(ct);
        var everyone = teachers.Select(t => (t.Id, Type: EmployeeType.Teacher, t.Email)).Concat(staff.Select(t => (t.Id, Type: EmployeeType.Staff, t.Email))).ToList();
        var demoTeacher = teachers.First(t => t.Email == "teacher@demo-school.in");
        var librarian = staff.First(t => t.Email == "library@demo-school.in");
        var clDay = dates.Count > 8 ? dates[^8] : dates.First();
        var r2 = new Random(707);
        foreach (var d in dates)
            foreach (var e in everyone)
            {
                var onLeave = e.Id == demoTeacher.Id && d == clDay;
                var roll = r2.NextDouble();
                var status = onLeave ? AttendanceStatus.Leave : roll < 0.03 ? AttendanceStatus.Absent : roll < 0.09 ? AttendanceStatus.Late : AttendanceStatus.Present;
                var inAt = status == AttendanceStatus.Late ? new TimeOnly(7, 50).AddMinutes(r2.Next(30)) : status == AttendanceStatus.Present ? new TimeOnly(7, 15 + r2.Next(20)) : (TimeOnly?)null;
                db.EmployeeAttendance.Add(new EmployeeAttendance { EmployeeId = e.Id, EmployeeType = e.Type, Date = d, Status = status, CheckIn = inAt,
                    CheckOut = inAt is null ? null : new TimeOnly(15, r2.Next(40)), Source = onLeave ? "leave" : "manual", MarkedByUserId = admin.Id,
                    Remarks = onLeave ? "CL approved" : null });
            }
        db.EmployeeLeaves.Add(new EmployeeLeave { EmployeeId = demoTeacher.Id, EmployeeType = EmployeeType.Teacher, LeaveTypeId = types["CL"].Id, AcademicSessionId = session.Id,
            FromDate = clDay, ToDate = clDay, Days = 1, Reason = "Personal work", Status = LeaveStatus.Approved, AppliedByUserId = demoTeacher.UserId!.Value,
            ReviewedBy = (await db.Users.FirstAsync(u => u.Email == "principal@demo-school.in", ct)).Id, ReviewedAt = DateTime.UtcNow.AddDays(-12) });
        var slFrom = NextWorking(NextWorking(today));
        var slTo = NextWorking(slFrom);
        db.EmployeeLeaves.Add(new EmployeeLeave { EmployeeId = librarian.Id, EmployeeType = EmployeeType.Staff, LeaveTypeId = types["SL"].Id, AcademicSessionId = session.Id,
            FromDate = slFrom, ToDate = slTo, Days = 2, Reason = "Minor surgery and rest", AppliedByUserId = librarian.UserId!.Value });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Homework for Class 6 (Maths by the demo Teacher, English) and Class 10 (Science): one due soon with some work in,
    /// one past due with marks given, one notebook homework, plus study material links.
    /// </summary>
    private static async Task SeedHomeworkAsync(AppDbContext db, CancellationToken ct)
    {
        var session = await db.AcademicSessions.FirstAsync(s => s.IsCurrent, ct);
        var now = DateTime.UtcNow;
        var ist = TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata");
        DateTime DueIst(int days, int hour) => TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeFromUtc(now, ist).Date.AddDays(days).AddHours(hour), DateTimeKind.Unspecified), ist);
        var teachers = await db.Teachers.ToDictionaryAsync(t => t.Specialization ?? t.FullName, ct);
        var subjects = await db.Subjects.ToDictionaryAsync(s => s.Code, ct);
        var sections = await db.Sections.Include(s => s.Class).Where(s => s.AcademicSessionId == session.Id).ToListAsync(ct);
        Section Sec(string c, string n) => sections.Single(s => s.Class.Name == c && s.Name == n);
        var roster = await db.StudentEnrollments.Where(e => e.AcademicSessionId == session.Id && e.IsCurrent)
            .Select(e => new { e.StudentId, e.SectionId, e.RollNumber }).ToListAsync(ct);
        var rnd = new Random(707);

        Homework Add(string spec, string subject, string title, string text, int assignedDaysAgo, DateTime due, bool submit, decimal? max, params Section[] secs)
        {
            var h = new Homework { TeacherId = teachers[spec].Id, SubjectId = subjects[subject].Id, AcademicSessionId = session.Id, Title = title, Description = text,
                AssignedAt = now.AddDays(-assignedDaysAgo), DueAt = due, RequiresSubmission = submit, MaxScore = max, AllowLateSubmission = true };
            foreach (var s in secs) h.Assignments.Add(new Assignment { SectionId = s.Id });
            db.Homework.Add(h);
            return h;
        }
        void Work(Homework h, Section sec, double share, bool evaluate, Teacher by)
        {
            var a = h.Assignments.Single(x => x.SectionId == sec.Id);
            foreach (var st in roster.Where(r => r.SectionId == sec.Id).OrderBy(r => r.RollNumber))
            {
                if (st.RollNumber == 1 && h.DueAt > now) continue;           // Aarav still has the upcoming one to do
                if (rnd.NextDouble() > share) continue;
                var late = rnd.NextDouble() < 0.15 && h.DueAt < now;
                var at = late ? h.DueAt.AddHours(5) : h.DueAt.AddHours(-rnd.Next(4, 40));
                if (at > now.AddMinutes(-30)) at = now.AddMinutes(-30 - rnd.Next(600));     // never in the future
                var sub = new AssignmentSubmission { AssignmentId = a.Id, StudentId = st.StudentId, SubmittedAt = at < h.AssignedAt ? h.AssignedAt.AddHours(2) : at,
                    Content = "Done. Please see my answers.", Status = late ? SubmissionStatus.Late : SubmissionStatus.Submitted, IsLate = late, Attempts = 1 };
                db.AssignmentSubmissions.Add(sub);
                if (evaluate)
                {
                    sub.Status = SubmissionStatus.Evaluated;
                    db.AssignmentEvaluations.Add(new AssignmentEvaluation { SubmissionId = sub.Id, EvaluatedByTeacherId = by.Id, EvaluatedAt = h.DueAt.AddDays(1),
                        Score = h.MaxScore is { } m ? Math.Round(m * (decimal)(0.55 + rnd.NextDouble() * 0.45)) : null, Feedback = rnd.Next(3) == 0 ? "Neat work, keep it up." : null });
                }
            }
        }

        var maths = teachers["Mathematics"];
        var past = Add("Mathematics", "MATH", "Exercise 3.2 — Playing with numbers", "Solve all questions of Exercise 3.2 (NCERT). Show the working for each question.",
            6, DueIst(-1, 18), true, 20, Sec("Class 6", "A"), Sec("Class 6", "B"));
        Work(past, Sec("Class 6", "A"), 0.85, true, maths); Work(past, Sec("Class 6", "B"), 0.8, true, maths);
        var soon = Add("Mathematics", "MATH", "Fractions worksheet", "Worksheet questions 1–15 on adding and subtracting fractions. Write answers in the simplest form and attach a photo of your work.",
            1, DueIst(2, 18), true, 10, Sec("Class 6", "A"), Sec("Class 6", "B"));
        Work(soon, Sec("Class 6", "A"), 0.4, false, maths);
        Add("Mathematics", "MATH", "Learn tables 12 to 15", "Learn multiplication tables 12 to 15. Oral test in class.", 0, DueIst(1, 8), false, null, Sec("Class 6", "A"), Sec("Class 6", "B"));
        Add("English", "ENG", "Essay: My favourite festival", "Write an essay of 150–200 words on your favourite festival. Use at least five new words from Chapter 4.",
            0, DueIst(4, 18), true, 10, Sec("Class 6", "A"));
        var sci = Add("Science", "SCI", "Light, shadows and reflections — questions", "Answer questions 1–8 at the end of the chapter in your own words.",
            3, DueIst(-2, 18), true, 16, Sec("Class 10", "A"), Sec("Class 10", "B"));
        Work(sci, Sec("Class 10", "A"), 0.75, false, teachers["Science"]);

        var teacherUser = await db.Users.FirstAsync(u => u.Email == "teacher@demo-school.in", ct);
        var c6 = sections.First(s => s.Class.Name == "Class 6").ClassId;
        db.LearningMaterials.AddRange(
            new LearningMaterial { ClassId = c6, SubjectId = subjects["MATH"].Id, AcademicSessionId = session.Id, MaterialType = "Syllabus", Title = "Mathematics syllabus 2026-27",
                Description = "Term-wise chapters and assessment plan.", LinkUrl = "https://ncert.nic.in/textbook.php", UploadedBy = teacherUser.Id },
            new LearningMaterial { ClassId = c6, SubjectId = subjects["MATH"].Id, AcademicSessionId = session.Id, MaterialType = "Notes", Title = "Fractions — video lesson",
                Description = "Watch before attempting the worksheet.", LinkUrl = "https://diksha.gov.in/", UploadedBy = teacherUser.Id });
        await db.SaveChangesAsync(ct);
    }

    private sealed class NowClock : Application.Common.IClock { public DateTime UtcNow => DateTime.UtcNow; }

    /// <summary>
    /// Exams for Classes 6 and 10: Periodic Test 1 (July, published), Half Yearly (September: marks in, Class 6 Maths still in
    /// approval) and Periodic Test 2 (next week, date sheet only).
    /// </summary>
    private static async Task SeedExamsAsync(AppDbContext db, CancellationToken ct)
    {
        var session = await db.AcademicSessions.FirstAsync(s => s.IsCurrent, ct);
        var admin = await db.Users.FirstAsync(u => u.Email == "admin@demo-school.in", ct);
        var teacherUser = await db.Users.FirstAsync(u => u.Email == "teacher@demo-school.in", ct);
        var principal = await db.Users.FirstAsync(u => u.Email == "principal@demo-school.in", ct);
        var classes = await db.Classes.Where(c => c.Name == "Class 6" || c.Name == "Class 10").ToDictionaryAsync(c => c.Name, ct);
        var classSubjects = await db.ClassSubjects.Where(cs => cs.AcademicSessionId == session.Id && classes.Values.Select(c => c.Id).Contains(cs.ClassId))
            .Select(cs => new { cs.ClassId, cs.SubjectId, cs.Subject.Code }).ToListAsync(ct);
        var sections = await db.Sections.Where(x => x.AcademicSessionId == session.Id && classes.Values.Select(c => c.Id).Contains(x.ClassId)).ToListAsync(ct);
        var roster = await db.StudentEnrollments.Where(e => e.IsCurrent && sections.Select(x => x.Id).Contains(e.SectionId))
            .Select(e => new { e.StudentId, e.SectionId, e.RollNumber }).ToListAsync(ct);
        var ability = roster.ToDictionary(r => r.StudentId, r => 0.45 + new Random(r.StudentId.GetHashCode()).NextDouble() * 0.5);
        var rnd = new Random(808);
        var mathsId = classSubjects.First(x => x.Code == "MATH").SubjectId;

        Examination Exam(string name, string type, DateOnly from, DateOnly to, decimal weight) =>
            new() { AcademicSessionId = session.Id, Name = name, ExamType = type, StartDate = from, EndDate = to, WeightagePercent = weight, ShowRank = true,
                PrincipalRemarks = "Keep working steadily. Regular revision makes a big difference." };
        List<ExaminationSubject> Papers(Examination e, DateOnly first, decimal max, decimal pass, params string[] classNames)
        {
            var list = new List<ExaminationSubject>();
            foreach (var cn in classNames)
            {
                var d = first;
                foreach (var cs in classSubjects.Where(x => x.ClassId == classes[cn].Id).OrderBy(x => x.Code))
                {
                    while (d.DayOfWeek == DayOfWeek.Sunday) d = d.AddDays(1);
                    list.Add(new ExaminationSubject { ExaminationId = e.Id, ClassId = classes[cn].Id, SubjectId = cs.SubjectId, ExamDate = d, StartTime = new(9, 0), EndTime = new(max > 50 ? 12 : 10, 0),
                        MaxTheoryMarks = max, PassingMarks = pass });
                    d = d.AddDays(1);
                }
            }
            db.ExaminationSubjects.AddRange(list);
            return list;
        }
        void Marks(IEnumerable<ExaminationSubject> papers, Func<ExaminationSubject, Section, ResultStatus> status)
        {
            foreach (var p in papers)
                foreach (var sec in sections.Where(x => x.ClassId == p.ClassId))
                {
                    var st = status(p, sec);
                    db.MarksSheets.Add(new MarksSheet { ExaminationSubjectId = p.Id, SectionId = sec.Id, Status = st,
                        SubmittedBy = st >= ResultStatus.Submitted ? teacherUser.Id : null, SubmittedAt = st >= ResultStatus.Submitted ? DateTime.UtcNow.AddDays(-10) : null,
                        ApprovedBy = st >= ResultStatus.Approved ? principal.Id : null, ApprovedAt = st >= ResultStatus.Approved ? DateTime.UtcNow.AddDays(-9) : null });
                    foreach (var r in roster.Where(x => x.SectionId == sec.Id))
                    {
                        var absent = rnd.NextDouble() < 0.02;
                        var score = Math.Clamp(Math.Round((decimal)(ability[r.StudentId] + (rnd.NextDouble() - 0.5) * 0.25) * p.MaxTheoryMarks * 2, MidpointRounding.AwayFromZero) / 2, 0, p.MaxTheoryMarks);
                        db.StudentMarks.Add(new StudentMark { ExaminationSubjectId = p.Id, StudentId = r.StudentId, IsAbsent = absent, TheoryMarks = absent ? null : score,
                            EnteredByUserId = admin.Id, Status = st });
                    }
                }
        }

        var pt1 = Exam("Periodic Test 1", "Periodic Test", new(2026, 7, 13), new(2026, 7, 22), 10);
        db.Examinations.Add(pt1);
        Marks(Papers(pt1, new(2026, 7, 13), 20, 7, "Class 6", "Class 10"), (_, _) => ResultStatus.Approved);

        var hy = Exam("Half Yearly 2026", "Half Yearly", new(2026, 9, 14), new(2026, 9, 26), 40);
        db.Examinations.Add(hy);
        var hyPapers = Papers(hy, new(2026, 9, 14), 80, 27, "Class 6");
        var sixA = sections.First(x => x.ClassId == classes["Class 6"].Id && x.Name == "A").Id;
        Marks(hyPapers, (p, sec) => p.SubjectId == mathsId ? (sec.Id == sixA ? ResultStatus.Submitted : ResultStatus.Draft) : ResultStatus.Approved);

        var pt2 = Exam("Periodic Test 2", "Periodic Test", DateOnly.FromDateTime(DateTime.UtcNow.AddDays(6)), DateOnly.FromDateTime(DateTime.UtcNow.AddDays(14)), 10);
        db.Examinations.Add(pt2);
        Papers(pt2, DateOnly.FromDateTime(DateTime.UtcNow.AddDays(6)), 20, 7, "Class 6");
        await db.SaveChangesAsync(ct);

        // Publish PT1 the same way the app does.
        var calc = new Application.Exams.ResultCalculator(db, new NowClock());
        await calc.ComputeAndStoreAsync(pt1, ct);
        pt1.ResultStatus = ResultStatus.Published; pt1.PublishedAt = DateTime.UtcNow.AddDays(-120); pt1.PublishedBy = principal.Id;
        await db.SaveChangesAsync(ct);
    }

    private static async Task SeedAcademicStructureAsync(AppDbContext db, CancellationToken ct)
    {
        var previous = new AcademicSession { Name = "2025-26", StartDate = new(2025, 4, 1), EndDate = new(2026, 3, 31), IsLocked = true };
        var current = new AcademicSession { Name = "2026-27", StartDate = new(2026, 4, 1), EndDate = new(2027, 3, 31), IsCurrent = true };
        db.AcademicSessions.AddRange(previous, current);

        string[] classNames = ["Nursery", "LKG", "UKG", .. Enumerable.Range(1, 12).Select(i => $"Class {i}")];
        var classes = classNames.Select((n, i) => new SchoolClass { Name = n, DisplayOrder = i + 1 }).ToList();
        db.Classes.AddRange(classes);
        foreach (var c in classes)
            foreach (var s in c.DisplayOrder <= 3 ? new[] { "A" } : ["A", "B"])
                db.Sections.Add(new Section { ClassId = c.Id, AcademicSessionId = current.Id, Name = s, Capacity = c.DisplayOrder <= 3 ? 25 : 40, RoomNumber = $"{c.DisplayOrder:00}{s}" });

        var subjects = new (string code, string name, bool practical)[]
        {
            ("ENG", "English", false), ("HIN", "Hindi", false), ("MATH", "Mathematics", false), ("EVS", "Environmental Studies", false),
            ("SCI", "Science", true), ("SST", "Social Science", false), ("COMP", "Computer Science", true), ("PUN", "Punjabi", false),
            ("PHY", "Physics", true), ("CHEM", "Chemistry", true), ("BIO", "Biology", true), ("ACC", "Accountancy", false),
            ("ECO", "Economics", false), ("BST", "Business Studies", false)
        }.ToDictionary(s => s.code, s => new Subject { Code = s.code, Name = s.name, HasPractical = s.practical, IsElective = s.code is "PUN" or "COMP" });
        db.Subjects.AddRange(subjects.Values);

        foreach (var c in classes)
        {
            string[] codes = c.DisplayOrder switch
            {
                <= 3 => ["ENG", "HIN", "MATH", "EVS"],
                <= 8 => ["ENG", "HIN", "MATH", "EVS", "COMP", "PUN"],
                <= 13 => ["ENG", "HIN", "MATH", "SCI", "SST", "COMP", "PUN"],
                _ => ["ENG", "PHY", "CHEM", "MATH", "BIO", "ACC", "ECO", "BST", "COMP"]
            };
            foreach (var code in codes)
                db.ClassSubjects.Add(new ClassSubject { ClassId = c.Id, SubjectId = subjects[code].Id, AcademicSessionId = current.Id, PeriodsPerWeek = code is "ENG" or "MATH" ? 6 : 4 });
        }

        var holidays = new (string name, DateOnly from, DateOnly to)[]
        {
            ("Summer Vacation", new(2026, 6, 1), new(2026, 6, 30)), ("Independence Day", new(2026, 8, 15), new(2026, 8, 15)),
            ("Gandhi Jayanti", new(2026, 10, 2), new(2026, 10, 2)), ("Dussehra", new(2026, 10, 20), new(2026, 10, 20)),
            ("Diwali Break", new(2026, 11, 7), new(2026, 11, 10)), ("Guru Nanak Jayanti", new(2026, 11, 24), new(2026, 11, 24)),
            ("Winter Break", new(2026, 12, 25), new(2027, 1, 3)), ("Republic Day", new(2027, 1, 26), new(2027, 1, 26)),
            ("Holi", new(2027, 3, 22), new(2027, 3, 22))
        };
        foreach (var (name, from, to) in holidays)
            db.Holidays.Add(new Holiday { AcademicSessionId = current.Id, Name = name, FromDate = from, ToDate = to });

        var ist = TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata");
        DateTime Ist(int y, int m, int d, int h) => TimeZoneInfo.ConvertTimeToUtc(new DateTime(y, m, d, h, 0, 0, DateTimeKind.Unspecified), ist);
        db.Events.AddRange(
            new SchoolEvent { Title = "Annual Sports Day", StartsAt = Ist(2026, 12, 12, 9), EndsAt = Ist(2026, 12, 12, 14), Location = "School Ground", Audience = Domain.Enums.AudienceType.School },
            new SchoolEvent { Title = "Parent-Teacher Meeting", StartsAt = Ist(2026, 12, 19, 9), EndsAt = Ist(2026, 12, 19, 13), Location = "Classrooms", Audience = Domain.Enums.AudienceType.School },
            new SchoolEvent { Title = "Annual Day", StartsAt = Ist(2027, 2, 6, 17), EndsAt = Ist(2027, 2, 6, 20), Location = "Auditorium", Audience = Domain.Enums.AudienceType.School });

        await db.SaveChangesAsync(ct);
    }
}

public static class ScopeExtensions
{
    public static SchoolScope CreateScopeForSchool(this IServiceProvider sp, Guid schoolId)
    {
        var scope = sp.CreateScope();
        scope.ServiceProvider.GetRequiredService<ExecutionContextOverride>().RunAsSystem(schoolId);
        return new SchoolScope(scope);
    }

    public sealed class SchoolScope(IServiceScope scope) : IDisposable
    {
        public T Get<T>() where T : notnull => scope.ServiceProvider.GetRequiredService<T>();
        public void Dispose() => scope.Dispose();
    }
}
