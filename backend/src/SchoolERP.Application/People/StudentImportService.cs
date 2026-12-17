using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.People;

/// <summary>Reads and writes .xlsx files (implemented with ClosedXML in Infrastructure).</summary>
public interface ISpreadsheet
{
    /// <summary>First sheet; row 1 is the header. Date cells come back as yyyy-MM-dd. Blank rows are skipped.</summary>
    IReadOnlyList<(int Row, Dictionary<string, string> Cells)> Read(Stream xlsx, int maxRows);
    byte[] Write(IReadOnlyList<Sheet> sheets);
}

public sealed record Sheet(string Name, IReadOnlyList<string> Headers, IReadOnlyList<IReadOnlyList<object?>> Rows, IReadOnlyList<string>? Notes = null);

/// <summary>Bulk student import (validate everything first, then all-or-nothing) and export.</summary>
public sealed class StudentImportService(IAppDbContext db, ISpreadsheet sheets, NumberingService numbering, ParentService parents,
    StudentService students, Configuration.AcademicSessionService sessions)
{
    public const int MaxRows = 2000;
    private static readonly string[] Headers =
    [
        "Admission Number", "First Name", "Last Name", "Gender", "Date of Birth", "Admission Date", "Class", "Section", "Roll Number",
        "Blood Group", "Address", "Previous School", "PEN", "Father Name", "Father Mobile", "Mother Name", "Mother Mobile",
        "Guardian Name", "Guardian Mobile", "Parent Email"
    ];
    private static readonly string[] DateFormats = ["yyyy-MM-dd", "dd-MM-yyyy", "dd/MM/yyyy", "d-M-yyyy", "d/M/yyyy", "dd.MM.yyyy"];

    public async Task<byte[]> TemplateAsync(CancellationToken ct)
    {
        var sessionId = await CurrentSessionIdAsync(ct) ?? throw new BusinessRuleException("Create a current academic session first.");
        var sections = await db.Sections.AsNoTracking().Where(s => s.AcademicSessionId == sessionId)
            .OrderBy(s => s.Class.DisplayOrder).ThenBy(s => s.Name)
            .Select(s => new { Class = s.Class.Name, s.Name, s.Capacity, Enrolled = db.StudentEnrollments.Count(e => e.SectionId == s.Id && e.IsCurrent) })
            .ToListAsync(ct);
        return sheets.Write(
        [
            new Sheet("Students", Headers,
            [
                ["", "Aarav", "Sharma", "Male", "2015-06-14", "2026-04-01", sections.FirstOrDefault()?.Class ?? "Class 6", sections.FirstOrDefault()?.Name ?? "A",
                    "", "B+", "House 12, Sector 20, Zirakpur", "", "", "Rajesh Sharma", "9876543210", "Priya Sharma", "9876501234", "", "", "rajesh@example.com"]
            ],
            [
                "Required: First Name, Gender (Male/Female/Other), Date of Birth, Class, Section, and at least one parent mobile.",
                "Leave Admission Number empty to generate it. Dates: YYYY-MM-DD or DD-MM-YYYY.",
                "Parents are matched by mobile number, so siblings are linked to the same parent automatically. Delete the example row."
            ]),
            new Sheet("Classes", ["Class", "Section", "Capacity", "Enrolled", "Free"],
                sections.Select(s => (IReadOnlyList<object?>)[s.Class, s.Name, s.Capacity, s.Enrolled, s.Capacity - s.Enrolled]).ToList())
        ]);
    }

    public async Task<ImportResult> ImportAsync(Stream xlsx, bool commit, CancellationToken ct)
    {
        var sessionId = await CurrentSessionIdAsync(ct) ?? throw new BusinessRuleException("Create a current academic session first.");
        var session = await sessions.EditableAsync(sessionId, ct);

        IReadOnlyList<(int Row, Dictionary<string, string> Cells)> rows;
        try { rows = sheets.Read(xlsx, MaxRows + 1); }
        catch (Exception) { throw new BusinessRuleException("This is not a readable .xlsx file. Download the template and fill it in."); }
        if (rows.Count == 0) throw new BusinessRuleException("The file has no student rows.");
        if (rows.Count > MaxRows) throw new BusinessRuleException($"Import at most {MaxRows} students at a time.");
        var missingHeaders = new[] { "First Name", "Gender", "Date of Birth", "Class", "Section" }.Where(h => !rows[0].Cells.ContainsKey(h)).ToList();
        if (missingHeaders.Count > 0) throw new BusinessRuleException($"Missing columns: {string.Join(", ", missingHeaders)}. Use the template.");

        var sections = await db.Sections.Where(s => s.AcademicSessionId == sessionId)
            .Select(s => new { Section = s, ClassName = s.Class.Name, Enrolled = db.StudentEnrollments.Count(e => e.SectionId == s.Id && e.IsCurrent) })
            .ToListAsync(ct);
        var sectionIndex = sections.ToDictionary(s => Key(s.ClassName, s.Section.Name));
        var usedRolls = (await db.StudentEnrollments.Where(e => e.AcademicSessionId == sessionId && e.RollNumber != null)
            .Select(e => new { e.SectionId, e.RollNumber }).ToListAsync(ct)).Select(e => (e.SectionId, e.RollNumber!.Value)).ToHashSet();
        var fileAdmissions = rows.Select(r => Get(r.Cells, "Admission Number").ToUpperInvariant()).Where(a => a != "").ToList();
        var existingAdmissions = (await db.Students.IgnoreQueryFilters().Where(s => fileAdmissions.Contains(s.AdmissionNumber))
            .Select(s => s.AdmissionNumber).ToListAsync(ct)).ToHashSet();

        var errors = new List<ImportRowError>();
        var parsed = new List<(AdmitStudentRequest Req, Guid SectionId)>();
        var seenAdmissions = new HashSet<string>();
        var addedPerSection = new Dictionary<Guid, int>();

        foreach (var (rowNo, c) in rows)
        {
            var msgs = new List<string>();
            var first = Get(c, "First Name");
            if (first == "") msgs.Add("First Name is required.");
            if (!Enum.TryParse<Gender>(Get(c, "Gender"), true, out var gender) || !Enum.IsDefined(gender)) msgs.Add("Gender must be Male, Female or Other.");
            var dob = ParseDate(Get(c, "Date of Birth"));
            if (dob is null) msgs.Add("Date of Birth is missing or not a date.");
            else if (dob > DateOnly.FromDateTime(DateTime.UtcNow) || dob < DateOnly.FromDateTime(DateTime.UtcNow).AddYears(-25)) msgs.Add("Date of Birth looks wrong.");
            var admissionDateText = Get(c, "Admission Date");
            var admissionDate = admissionDateText == "" ? session.StartDate : ParseDate(admissionDateText);
            if (admissionDate is null) msgs.Add("Admission Date is not a date.");

            var admission = Get(c, "Admission Number").ToUpperInvariant();
            if (admission != "")
            {
                if (admission.Length > 30 || !admission.All(ch => char.IsLetterOrDigit(ch) || ch is '/' or '-' or '_')) msgs.Add("Admission Number has invalid characters.");
                if (existingAdmissions.Contains(admission)) msgs.Add($"Admission Number {admission} already exists.");
                if (!seenAdmissions.Add(admission)) msgs.Add($"Admission Number {admission} appears twice in the file.");
            }

            Guid sectionId = Guid.Empty;
            if (!sectionIndex.TryGetValue(Key(Get(c, "Class"), Get(c, "Section")), out var sec))
                msgs.Add($"Class '{Get(c, "Class")}' section '{Get(c, "Section")}' doesn't exist in {session.Name}.");
            else
            {
                sectionId = sec.Section.Id;
                var adding = addedPerSection.GetValueOrDefault(sectionId) + 1;
                if (sec.Enrolled + adding > sec.Section.Capacity) msgs.Add($"{sec.ClassName} {sec.Section.Name} would exceed its capacity of {sec.Section.Capacity}.");
                addedPerSection[sectionId] = adding;
            }

            int? roll = null;
            var rollText = Get(c, "Roll Number");
            if (rollText != "")
            {
                if (!int.TryParse(rollText, out var r) || r < 1 || r > 999) msgs.Add("Roll Number must be 1–999.");
                else if (sectionId != Guid.Empty && !usedRolls.Add((sectionId, r))) msgs.Add($"Roll Number {r} is already used in this section.");
                else roll = r;
            }

            var blood = Get(c, "Blood Group").ToUpperInvariant();
            if (blood != "" && !Validation.BloodGroups.Contains(blood)) msgs.Add("Blood Group must be like B+ or O-.");

            var parentList = new List<AdmitParent>();
            var email = Get(c, "Parent Email");
            if (email != "" && !email.Contains('@')) msgs.Add("Parent Email is not valid.");
            foreach (var (role, nameCol, mobileCol) in new[] { ("Father", "Father Name", "Father Mobile"), ("Mother", "Mother Name", "Mother Mobile"), ("Guardian", "Guardian Name", "Guardian Mobile") })
            {
                var name = Get(c, nameCol);
                var mobile = Get(c, mobileCol);
                if (name == "" && mobile == "") continue;
                if (Identifiers.NormalizeMobile(mobile) is null) { msgs.Add($"{mobileCol} is missing or not a valid mobile number."); continue; }
                if (name == "") { msgs.Add($"{nameCol} is required when {mobileCol} is given."); continue; }
                parentList.Add(new AdmitParent(null, name, mobile, parentList.Count == 0 && email != "" ? email : null, null, role, parentList.Count == 0));
            }
            if (parentList.Count == 0 && !msgs.Any(m => m.Contains("Mobile"))) msgs.Add("Give at least one parent with a mobile number.");

            if (msgs.Count > 0) { errors.Add(new ImportRowError(rowNo, msgs)); continue; }
            parsed.Add((new AdmitStudentRequest(admission == "" ? null : admission, first, Blank(Get(c, "Last Name")), dob!.Value, gender, blood == "" ? null : blood,
                Blank(Get(c, "Address")), Blank(Get(c, "Previous School")), Blank(Get(c, "PEN")), admissionDate!.Value, sectionId, roll, parentList), sectionId));
        }

        if (!commit || errors.Count > 0)
            return new ImportResult(rows.Count, parsed.Count, errors, false, 0, 0, 0);

        // All rows valid: reserve numbers, then create everything in one save (all-or-nothing).
        var generated = new Queue<string>(await numbering.NextAsync(NumberKind.Admission, session.StartDate.Year, parsed.Count(p => p.Req.AdmissionNumber is null), ct));
        int parentsCreated = 0, parentsReused = 0;
        foreach (var (req, sectionId) in parsed)
        {
            var resolved = await parents.ResolveForAdmissionAsync(req.Parents, ct);
            parentsCreated += resolved.Count(r => r.Created);
            parentsReused += resolved.Count(r => !r.Created);
            var student = new Student
            {
                AdmissionNumber = req.AdmissionNumber ?? generated.Dequeue(), AdmissionDate = req.AdmissionDate, FirstName = req.FirstName.Trim(),
                LastName = req.LastName, DateOfBirth = req.DateOfBirth, Gender = req.Gender, BloodGroup = req.BloodGroup, Address = req.Address,
                PreviousSchool = req.PreviousSchool, PenNumber = req.PenNumber
            };
            db.Students.Add(student);
            db.StudentEnrollments.Add(new StudentEnrollment
            {
                StudentId = student.Id, AcademicSessionId = sessionId, SectionId = sectionId, RollNumber = req.RollNumber,
                EnrolledOn = req.AdmissionDate < session.StartDate ? session.StartDate : req.AdmissionDate, IsCurrent = true
            });
            parents.AddLinks(student.Id, resolved);
        }
        await db.SaveChangesAsync(ct);
        return new ImportResult(rows.Count, parsed.Count, [], true, parsed.Count, parentsCreated, parentsReused);
    }

    public async Task<byte[]> ExportAsync(StudentListQuery q, CancellationToken ct)
    {
        var all = await students.ListAsync(q with { Page = 1, PageSize = 200 }, ct);
        var items = all.Items.ToList();
        for (var page = 2; page <= all.TotalPages && page <= 50; page++)
            items.AddRange((await students.ListAsync(q with { Page = page, PageSize = 200 }, ct)).Items);

        var ids = items.Select(i => i.Id).ToList();
        var extra = await db.Students.AsNoTracking().Where(s => ids.Contains(s.Id))
            .Select(s => new { s.Id, s.AdmissionDate, s.BloodGroup, s.Address, s.PenNumber,
                Email = s.Parents.OrderByDescending(p => p.IsPrimaryContact).Select(p => p.Parent.Email).FirstOrDefault() })
            .ToDictionaryAsync(s => s.Id, ct);

        return sheets.Write(
        [
            new Sheet("Students",
                ["Admission Number", "Name", "Class", "Section", "Roll Number", "Gender", "Date of Birth", "Status", "Admission Date",
                 "Blood Group", "Primary Parent", "Parent Mobile", "Parent Email", "Address", "PEN"],
                items.Select(i =>
                {
                    var x = extra[i.Id];
                    return (IReadOnlyList<object?>)[i.AdmissionNumber, i.FullName, i.ClassName, i.SectionName, i.RollNumber, i.Gender.ToString(), i.DateOfBirth,
                        i.Status.ToString(), x.AdmissionDate, x.BloodGroup, i.PrimaryParentName, i.PrimaryParentMobile, x.Email, x.Address, x.PenNumber];
                }).ToList())
        ]);
    }

    private static string Key(string cls, string section)
    {
        var c = cls.Trim().ToLowerInvariant();
        if (int.TryParse(c, out var n)) c = $"class {n}";          // "6" → "class 6"
        return $"{c}|{section.Trim().ToUpperInvariant()}";
    }

    private static string Get(Dictionary<string, string> c, string key) => c.TryGetValue(key, out var v) ? v.Trim() : "";
    private static string? Blank(string v) => v == "" ? null : v;

    private static DateOnly? ParseDate(string v) =>
        DateOnly.TryParseExact(v.Trim(), DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    private async Task<Guid?> CurrentSessionIdAsync(CancellationToken ct) =>
        await db.AcademicSessions.Where(s => s.IsCurrent).Select(s => (Guid?)s.Id).FirstOrDefaultAsync(ct);
}
