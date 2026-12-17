using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using ClosedXML.Excel;
using SchoolERP.Application.Auth;
using SchoolERP.Application.Common;
using SchoolERP.Application.Configuration;
using SchoolERP.Application.Identity;
using SchoolERP.Application.People;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Tests.Integration;

/// <summary>Phase 4 against real PostgreSQL. Seed: Class 6 A/B taught by the demo teacher; the demo parent has two children.</summary>
public class PeopleTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private const string Demo = "DEMO";
    private static readonly System.Text.Json.JsonSerializerOptions J = ApiFactory.Json;
    private Task<HttpClient> Admin() => api.ClientForAsync(Demo, "admin@demo-school.in");
    private static async Task<T> Read<T>(HttpResponseMessage r)
    {
        if (!r.IsSuccessStatusCode) throw new Xunit.Sdk.XunitException($"{(int)r.StatusCode}: {await r.Content.ReadAsStringAsync()}");
        return (await r.Content.ReadFromJsonAsync<T>(J))!;
    }

    private static async Task<SectionItem> Section(HttpClient c, string cls, string sec) =>
        (await c.GetFromJsonAsync<List<ClassItem>>("/api/v1/classes", J))!.Single(x => x.Name == cls).Sections.Single(s => s.Name == sec);

    private static AdmitStudentRequest Admission(Guid sectionId, string first, string fatherMobile, string? number = null) =>
        new(number, first, "Test", new DateOnly(2015, 5, 5), Gender.Female, "B+", "Zirakpur", null, null, new DateOnly(2026, 6, 1), sectionId, null,
            [new AdmitParent(null, "Father " + first, fatherMobile, null, "Engineer", "Father", true)]);

    // ---------------- Admission ----------------

    [Fact]
    public async Task Admission_generates_number_and_links_siblings_by_parent_mobile()
    {
        var admin = await Admin();
        var c7a = await Section(admin, "Class 7", "A");
        var first = await Read<AdmitStudentResult>(await admin.PostAsJsonAsync("/api/v1/students", Admission(c7a.Id, "Meera", "9123400001"), J));
        Assert.Matches(@"^2026/\d{4}$", first.Student.AdmissionNumber);
        Assert.Equal((1, 0), (first.ParentsCreated, first.ParentsReused));
        Assert.Equal("Class 7", first.Student.Current!.ClassName);

        var sibling = await Read<AdmitStudentResult>(await admin.PostAsJsonAsync("/api/v1/students", Admission(c7a.Id, "Kabir", "+91 91234 00001"), J));
        Assert.Equal((0, 1), (sibling.ParentsCreated, sibling.ParentsReused));
        Assert.NotEqual(first.Student.AdmissionNumber, sibling.Student.AdmissionNumber);

        var parent = await admin.GetFromJsonAsync<ParentDetail>($"/api/v1/parents/{first.Student.Parents[0].ParentId}", J);
        Assert.Equal(["Kabir Test", "Meera Test"], parent!.Children.Select(c => c.StudentName).Order());

        var dup = await admin.PostAsJsonAsync("/api/v1/students", Admission(c7a.Id, "Copy", "9123400002", first.Student.AdmissionNumber), J);
        Assert.Equal(HttpStatusCode.Conflict, dup.StatusCode);
        var invalid = await admin.PostAsJsonAsync("/api/v1/students", Admission(c7a.Id, "", "123"), J);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
    }

    [Fact]
    public async Task Full_section_rejects_admission_and_roll_numbers_follow_name_order()
    {
        var admin = await Admin();
        var session = (await admin.GetFromJsonAsync<List<AcademicSessionItem>>("/api/v1/academic-sessions", J))!.Single(s => s.IsCurrent);
        var class8 = (await admin.GetFromJsonAsync<List<ClassItem>>("/api/v1/classes", J))!.Single(c => c.Name == "Class 8");
        var tiny = await Read<SectionItem>(await admin.PostAsJsonAsync("/api/v1/sections", new SaveSectionRequest(class8.Id, session.Id, "Z", 2, null, null), J));

        await Read<AdmitStudentResult>(await admin.PostAsJsonAsync("/api/v1/students", Admission(tiny.Id, "Zoya", "9123400011"), J));
        await Read<AdmitStudentResult>(await admin.PostAsJsonAsync("/api/v1/students", Admission(tiny.Id, "Arnav", "9123400012"), J));
        var full = await admin.PostAsJsonAsync("/api/v1/students", Admission(tiny.Id, "Extra", "9123400013"), J);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, full.StatusCode);
        Assert.Contains("full", await full.Content.ReadAsStringAsync());

        var rolls = await Read<RollNumberResult>(await admin.PostAsJsonAsync($"/api/v1/sections/{tiny.Id}/roll-numbers", new RollNumberRequest("name"), J));
        Assert.Equal(2, rolls.Assigned);
        var list = await admin.GetFromJsonAsync<PagedResult<StudentListItem>>($"/api/v1/students?sectionId={tiny.Id}", J);
        Assert.Equal([("Arnav Test", 1), ("Zoya Test", 2)], list!.Items.Select(i => (i.FullName, i.RollNumber ?? 0)));
    }

    // ---------------- Relationship scoping ----------------

    [Fact]
    public async Task Teachers_and_parents_only_see_their_own_students()
    {
        var admin = await Admin();
        var teacher = await api.ClientForAsync(Demo, "teacher@demo-school.in");
        var parent = await api.ClientForAsync(Demo, "parent@demo-school.in");

        var mine = await teacher.GetFromJsonAsync<PagedResult<StudentListItem>>("/api/v1/students?pageSize=200", J);
        Assert.NotEmpty(mine!.Items);
        Assert.All(mine.Items, s => Assert.Equal("Class 6", s.ClassName));

        var class10 = (await admin.GetFromJsonAsync<PagedResult<StudentListItem>>("/api/v1/students?search=2026&pageSize=200", J))!
            .Items.First(s => s.ClassName == "Class 10");
        Assert.Equal(HttpStatusCode.NotFound, (await teacher.GetAsync($"/api/v1/students/{class10.Id}")).StatusCode);

        // Parent: no student list permission, but can open their own two children and nobody else.
        Assert.Equal(HttpStatusCode.Forbidden, (await parent.GetAsync("/api/v1/students")).StatusCode);
        var children = (await admin.GetFromJsonAsync<PagedResult<StudentListItem>>("/api/v1/students?search=parent", J))!.Items;
        Assert.Equal(2, children.Count);
        foreach (var c in children) Assert.Equal(HttpStatusCode.OK, (await parent.GetAsync($"/api/v1/students/{c.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await parent.GetAsync($"/api/v1/students/{class10.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await teacher.PostAsJsonAsync("/api/v1/students", Admission(class10.SectionId!.Value, "X", "9123400099"), J)).StatusCode);
    }

    [Fact]
    public async Task Student_documents_are_only_downloadable_by_people_who_can_see_the_student()
    {
        var admin = await Admin();
        var c6a = await Section(admin, "Class 6", "A");
        var student = (await admin.GetFromJsonAsync<PagedResult<StudentListItem>>($"/api/v1/students?sectionId={c6a.Id}&pageSize=50", J))!
            .Items.First(s => !s.FullName.EndsWith("Parent"));

        var pdf = "%PDF-1.4\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF"u8.ToArray();
        var form = new MultipartFormDataContent { { new StringContent("Birth certificate"), "documentType" } };
        var file = new ByteArrayContent(pdf);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(file, "file", "birth.pdf");
        var doc = await Read<DocumentItem>(await admin.PostAsync($"/api/v1/students/{student.Id}/documents", form));
        Assert.Equal("application/pdf", doc.ContentType);

        var teacher = await api.ClientForAsync(Demo, "teacher@demo-school.in");     // teaches 6 A
        var parent = await api.ClientForAsync(Demo, "parent@demo-school.in");       // not this child's parent
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"/api/v1/files/{doc.FileId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await teacher.GetAsync($"/api/v1/files/{doc.FileId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await parent.GetAsync($"/api/v1/files/{doc.FileId}")).StatusCode);

        var badType = new MultipartFormDataContent { { new StringContent("Selfie"), "documentType" }, { new ByteArrayContent(pdf), "file", "x.pdf" } };
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.PostAsync($"/api/v1/students/{student.Id}/documents", badType)).StatusCode);
    }

    // ---------------- Logins, leaving, ID cards ----------------

    [Fact]
    public async Task Student_login_uses_admission_number_and_transfer_disables_it()
    {
        var admin = await Admin();
        var c7b = await Section(admin, "Class 7", "B");
        var s = (await Read<AdmitStudentResult>(await admin.PostAsJsonAsync("/api/v1/students", Admission(c7b.Id, "Ishita", "9123400021"), J))).Student;

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.PostAsJsonAsync($"/api/v1/students/{s.Id}/login", new CreateLoginRequest(null, null), J)).StatusCode);
        await Read<CreateLoginResult>(await admin.PostAsJsonAsync($"/api/v1/students/{s.Id}/login", new CreateLoginRequest("Ishita@2026", null), J));
        var auth = await api.LoginAsync(Demo, s.AdmissionNumber.ToLowerInvariant(), "Ishita@2026");
        Assert.Contains("Student", auth.User.Roles);

        // The ID card QR verifies; a tampered one doesn't.
        var card = await admin.GetFromJsonAsync<IdCard>($"/api/v1/students/{s.Id}/id-card", J);
        var ok = await admin.GetFromJsonAsync<CardVerification>($"/api/v1/students/verify-card?token={Uri.EscapeDataString(card!.QrPayload)}", J);
        Assert.True(ok!.Valid);
        Assert.Equal("Ishita Test", ok.StudentName);
        var tampered = card.QrPayload[..^1] + (card.QrPayload[^1] == 'a' ? 'b' : 'a');
        Assert.False((await admin.GetFromJsonAsync<CardVerification>($"/api/v1/students/verify-card?token={tampered}", J))!.Valid);

        var moved = await Read<StudentDetail>(await admin.PostAsJsonAsync($"/api/v1/students/{s.Id}/transfer",
            new TransferStudentRequest(new DateOnly(2026, 11, 30), "Family relocated", "DPS Mohali", true), J));
        Assert.Equal(StudentStatus.Transferred, moved.Status);
        Assert.StartsWith("TC/2026/", moved.TransferCertificateNumber);
        Assert.Null(moved.Current);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await api.CreateClient().PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(Demo, s.AdmissionNumber, "Ishita@2026"))).StatusCode);
        Assert.False((await admin.GetFromJsonAsync<CardVerification>($"/api/v1/students/verify-card?token={Uri.EscapeDataString(card.QrPayload)}", J))!.Valid);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.PostAsJsonAsync($"/api/v1/students/{s.Id}/withdraw",
            new WithdrawStudentRequest(new DateOnly(2026, 12, 1), "Again"), J)).StatusCode);
    }

    [Fact]
    public async Task A_teacher_who_is_also_a_parent_gets_one_login_with_both_roles()
    {
        var admin = await Admin();
        var created = await Read<ParentDetail>(await admin.PostAsJsonAsync("/api/v1/parents",
            new SaveParentRequest("Demo Teacher", "9000000005", null, null, "Teacher", null), J));
        var login = await Read<CreateLoginResult>(await admin.PostAsJsonAsync($"/api/v1/parents/{created.Id}/login", new CreateLoginRequest(null, null), J));
        var users = await admin.GetFromJsonAsync<PagedResult<UserListItem>>("/api/v1/users?search=demo%20teacher", J);
        var teacherUser = Assert.Single(users!.Items);
        Assert.Equal(teacherUser.Id, login.UserId);
        Assert.Equal(["Parent", "Teacher"], teacherUser.Roles.Select(r => r.SystemRole.ToString()).Order());
    }

    // ---------------- Excel ----------------

    private static byte[] Workbook(params string[][] rows)
    {
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("Students");
        string[] headers = ["Admission Number", "First Name", "Last Name", "Gender", "Date of Birth", "Admission Date", "Class", "Section", "Roll Number",
            "Blood Group", "Address", "Previous School", "PEN", "Father Name", "Father Mobile", "Mother Name", "Mother Mobile", "Guardian Name", "Guardian Mobile", "Parent Email"];
        for (var i = 0; i < headers.Length; i++) ws.Cell(1, i + 1).Value = headers[i];
        for (var r = 0; r < rows.Length; r++)
            for (var c = 0; c < rows[r].Length; c++) ws.Cell(r + 2, c + 1).SetValue(rows[r][c]);
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    private static MultipartFormDataContent Upload(byte[] bytes) => new() { { new ByteArrayContent(bytes), "file", "students.xlsx" } };

    [Fact]
    public async Task Excel_import_validates_every_row_before_saving_anything()
    {
        var admin = await Admin();
        var template = await admin.GetAsync("/api/v1/students/import/template");
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", template.Content.Headers.ContentType!.MediaType);

        string[] good1 = ["", "Riya", "Bajwa", "Female", "2014-02-11", "", "Class 9", "A", "", "O+", "", "", "", "Harjit Bajwa", "9555500001", "", "", "", "", ""];
        string[] good2 = ["", "Arjun", "Bajwa", "male", "12-09-2016", "", "9", "b", "", "", "", "", "", "Harjit Bajwa", "9555500001", "Simran Bajwa", "9555500002", "", "", ""];
        string[] bad = ["", "", "X", "Robot", "not a date", "", "Class 99", "A", "abc", "Q+", "", "", "", "", "12345", "", "", "", "", ""];

        var dry = await Read<ImportResult>(await admin.PostAsync("/api/v1/students/import?commit=true", Upload(Workbook(good1, bad, good2))));
        Assert.False(dry.Committed);
        Assert.Equal((3, 2), (dry.TotalRows, dry.ValidRows));
        var err = Assert.Single(dry.Errors);
        Assert.Equal(3, err.Row);
        Assert.Contains(err.Messages, m => m.Contains("First Name"));
        Assert.Contains(err.Messages, m => m.Contains("Class 99"));
        var before = (await admin.GetFromJsonAsync<PagedResult<StudentListItem>>("/api/v1/students?search=bajwa", J))!.TotalCount;
        Assert.Equal(0, before);   // nothing saved

        var done = await Read<ImportResult>(await admin.PostAsync("/api/v1/students/import?commit=true", Upload(Workbook(good1, good2))));
        Assert.True(done.Committed);
        Assert.Equal(2, done.StudentsCreated);
        Assert.Equal(2, done.ParentsCreated);     // Harjit once (siblings share him) + Simran
        Assert.Equal(1, done.ParentsReused);
        var imported = (await admin.GetFromJsonAsync<PagedResult<StudentListItem>>("/api/v1/students?search=bajwa", J))!.Items;
        Assert.Equal(["Class 9 A", "Class 9 B"], imported.Select(i => $"{i.ClassName} {i.SectionName}").Order());

        // Export contains a header and the imported students.
        var export = await admin.GetAsync("/api/v1/students/export?search=bajwa");
        using var wb = new XLWorkbook(await export.Content.ReadAsStreamAsync());
        var ws = wb.Worksheet("Students");
        Assert.Equal("Admission Number", ws.Cell(1, 1).GetString());
        Assert.Equal(3, ws.RowsUsed().Count());
        Assert.Equal("+919555500001", ws.Cell(2, 12).GetString());
    }

    // ---------------- Employees ----------------

    [Fact]
    public async Task Teacher_assignments_follow_class_subjects_and_class_teacher_rules()
    {
        var admin = await Admin();
        var t = await Read<EmployeeDetail>(await admin.PostAsJsonAsync("/api/v1/employees/Teacher",
            new SaveEmployeeRequest(null, "Pooja Bhatia", Gender.Female, new DateOnly(1990, 1, 1), "9876512345", "pooja@demo-school.in",
                new DateOnly(2026, 7, 1), "TGT", "M.Sc., B.Ed.", "Chemistry", null), J));
        Assert.Matches("^EMP\\d{4}$", t.EmployeeCode);

        var c6a = await Section(admin, "Class 6", "A");
        var c8a = await Section(admin, "Class 8", "A");
        var subjects = (await admin.GetFromJsonAsync<List<SubjectItem>>("/api/v1/subjects", J))!;
        var acc = subjects.Single(s => s.Code == "ACC");
        var math = subjects.Single(s => s.Code == "MATH");

        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await admin.PostAsJsonAsync("/api/v1/teacher-assignments", new CreateAssignmentRequest(t.Id, c8a.Id, acc.Id), J)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,       // 6 A maths already has the demo teacher
            (await admin.PostAsJsonAsync("/api/v1/teacher-assignments", new CreateAssignmentRequest(t.Id, c6a.Id, math.Id), J)).StatusCode);
        // 8 A maths already has a teacher in the demo data: hand it over to the new teacher.
        foreach (var existing in (await admin.GetFromJsonAsync<List<AssignmentItem>>($"/api/v1/teacher-assignments?sectionId={c8a.Id}", J))!.Where(a => a.SubjectId == math.Id))
            Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/v1/teacher-assignments/{existing.Id}")).StatusCode);
        var assigned = await Read<AssignmentItem>(await admin.PostAsJsonAsync("/api/v1/teacher-assignments", new CreateAssignmentRequest(t.Id, c8a.Id, math.Id), J));
        Assert.Equal(6, assigned.PeriodsPerWeek);

        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync($"/api/v1/sections/{c8a.Id}/class-teacher", new SetClassTeacherRequest(t.Id), J)).StatusCode);
        var c8b = await Section(admin, "Class 8", "B");
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await admin.PutAsJsonAsync($"/api/v1/sections/{c8b.Id}/class-teacher", new SetClassTeacherRequest(t.Id), J)).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await admin.PostAsJsonAsync($"/api/v1/employees/Teacher/{t.Id}/relieve", new RelieveEmployeeRequest(new DateOnly(2026, 12, 31), "Moving"), J)).StatusCode);

        var detail = await admin.GetFromJsonAsync<EmployeeDetail>($"/api/v1/employees/Teacher/{t.Id}", J);
        Assert.Equal("Class 8", Assert.Single(detail!.ClassTeacherOf).ClassName);
        Assert.Single(detail.Assignments);

        var staff = await Read<EmployeeDetail>(await admin.PostAsJsonAsync("/api/v1/employees/Staff",
            new SaveEmployeeRequest(null, "Office Clerk", Gender.Male, null, "9876512399", null, new DateOnly(2026, 7, 1), "Clerk", null, "Office", null), J));
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await admin.PostAsJsonAsync($"/api/v1/employees/Staff/{staff.Id}/login", new CreateLoginRequest(null, null), J)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync("/api/v1/employees/Staff",
            new SaveEmployeeRequest(null, "Dup", Gender.Male, null, "9876512399", null, new DateOnly(2026, 7, 1), null, null, null, null), J)).StatusCode);

        var list = await admin.GetFromJsonAsync<PagedResult<EmployeeListItem>>("/api/v1/employees?search=pooja", J);
        Assert.Equal("Class 8 A", Assert.Single(list!.Items).ClassTeacherOf);
    }
}

/// <summary>Promotion mutates the year structure, so it gets its own database.</summary>
public class PromotionTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private static readonly System.Text.Json.JsonSerializerOptions J = ApiFactory.Json;

    [Fact]
    public async Task Section_promotion_promotes_detains_graduates_and_keeps_history()
    {
        var admin = await api.ClientForAsync("DEMO", "admin@demo-school.in");
        var current = (await admin.GetFromJsonAsync<List<AcademicSessionItem>>("/api/v1/academic-sessions", J))!.Single(s => s.IsCurrent);
        // The demo data already has 2027-28 (admissions for next year); create it only if missing.
        var next = (await admin.GetFromJsonAsync<List<AcademicSessionItem>>("/api/v1/academic-sessions", J))!.FirstOrDefault(s => s.Name == "2027-28")
            ?? await (await admin.PostAsJsonAsync("/api/v1/academic-sessions", new SaveAcademicSessionRequest("2027-28", new(2027, 4, 1), new(2028, 3, 31)), J))
            .Content.ReadFromJsonAsync<AcademicSessionItem>(J);
        await admin.PostAsJsonAsync($"/api/v1/academic-sessions/{next!.Id}/copy-structure", new CopyStructureRequest(current.Id, true, true), J);

        var nowClasses = (await admin.GetFromJsonAsync<List<ClassItem>>("/api/v1/classes", J))!;
        var nextClasses = (await admin.GetFromJsonAsync<List<ClassItem>>($"/api/v1/classes?sessionId={next.Id}", J))!;
        var from = nowClasses.Single(c => c.Name == "Class 6").Sections.Single(s => s.Name == "B");
        var to7B = nextClasses.Single(c => c.Name == "Class 7").Sections.Single(s => s.Name == "B");
        var stay6B = nextClasses.Single(c => c.Name == "Class 6").Sections.Single(s => s.Name == "B");

        var pupils = (await admin.GetFromJsonAsync<PagedResult<StudentListItem>>($"/api/v1/students?sectionId={from.Id}&pageSize=100", J))!.Items;
        var items = pupils.Select((p, i) => new PromotionItem(p.Id, i == 0 ? PromotionAction.Detain : PromotionAction.Promote, i == 0 ? stay6B.Id : to7B.Id)).ToList();

        var wrong = await admin.PostAsJsonAsync("/api/v1/students/promote",
            new PromoteRequest(from.Id, next.Id, [new PromotionItem(pupils[1].Id, PromotionAction.Promote, stay6B.Id)]), J);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, wrong.StatusCode);      // "promotion" into the same class

        var res = await (await admin.PostAsJsonAsync("/api/v1/students/promote", new PromoteRequest(from.Id, next.Id, items), J)).Content.ReadFromJsonAsync<PromoteResult>(J);
        Assert.Equal((pupils.Count - 1, 1, 0), (res!.Promoted, res.Detained, res.Graduated));

        var again = await admin.PostAsJsonAsync("/api/v1/students/promote", new PromoteRequest(from.Id, next.Id, items), J);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, again.StatusCode);

        // History: this year still shows 6 B; next year shows 7 B. The 6 B count this session is unchanged (they finished the year).
        var detail = await admin.GetFromJsonAsync<StudentDetail>($"/api/v1/students/{pupils[1].Id}", J);
        Assert.Equal(["Class 7 B 2027-28", "Class 6 B 2026-27"], detail!.History.Select(h => $"{h.ClassName} {h.SectionName} {h.SessionName}"));
        Assert.Equal(pupils.Count, (await admin.GetFromJsonAsync<List<ClassItem>>("/api/v1/classes", J))!.Single(c => c.Name == "Class 6").Sections.Single(s => s.Name == "B").StudentCount);

        // Class 12 graduates.
        var c12 = nowClasses.Single(c => c.Name == "Class 12").Sections.Single(s => s.Name == "A");
        var seniors = (await admin.GetFromJsonAsync<PagedResult<StudentListItem>>($"/api/v1/students?sectionId={c12.Id}&pageSize=100", J))!.Items;
        var grad = await (await admin.PostAsJsonAsync("/api/v1/students/promote",
            new PromoteRequest(c12.Id, next.Id, seniors.Select(s => new PromotionItem(s.Id, PromotionAction.Graduate, null)).ToList()), J)).Content.ReadFromJsonAsync<PromoteResult>(J);
        Assert.Equal(seniors.Count, grad!.Graduated);
        Assert.All((await admin.GetFromJsonAsync<PagedResult<StudentListItem>>($"/api/v1/students?sectionId={c12.Id}&pageSize=100", J))!.Items,
            s => Assert.Equal(StudentStatus.Alumni, s.Status));
    }
}
