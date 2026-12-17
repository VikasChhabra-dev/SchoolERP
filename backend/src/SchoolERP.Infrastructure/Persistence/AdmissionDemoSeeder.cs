using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SchoolERP.Application.Admissions;
using SchoolERP.Application.Common;
using SchoolERP.Application.Payments;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Infrastructure.Persistence;

/// <summary>
/// Demo admissions for 2027-28, through the real services: the portal open for Nursery, LKG, UKG, Class 1, Class 6, Class 9 and Class 11
/// with seats, age rules and a ₹500 application fee; about thirty applications over the last four weeks (online and walk-in) with
/// documents, fees paid online (simulator) and at the counter, interviews, offers, a full LKG with a waitlist, rejections, a withdrawal,
/// two enrolled; and a dozen enquiries with follow-ups. The 2027-28 session is created with sections so offers can be enrolled.
/// Demo tracking: application APP/2027/0001 with code DEMOK-IDS27.
/// </summary>
public static class AdmissionDemoSeeder
{
    public const string DemoTrackingCode = "DEMOK-IDS27";
    private static readonly TimeSpan Ist = TimeSpan.FromHours(5.5);
    private static void At(DateTime localIst) => SystemClock.SeedOverride.Value = DateTime.SpecifyKind(localIst - Ist, DateTimeKind.Utc);

    private const string AvatarPng = "iVBORw0KGgoAAAANSUhEUgAAAGAAAAB4CAIAAACCf2CZAAABoElEQVR42u3bMVLDMBAFUGeHQ3EBWg5LywU4BxUlR6CkCoxtaVfrvG0zY61eviInkW+fX9+bul+BABAgQIAAAQIESAECBAgQIECAAKnfelqhibf3j3svvb481/Z2K/zJ9Q+XdaRqgHbR1DJlAx2mqWKKdjoDr7MW0NhZpRlFR51Mo2iqk2YUfXVyrh+tu08YxVeNOqDMzXjeWBJUBJQZn6kjShCgBYHy19e8cSUIECBAgAABAgRoYFX9hzVjXAkCtCZQ/iqbNKIE1QFlhmjeWBJUCpQToqmjROvuE64frd/hhIRG3w/RnPUbTTeatC0yOt7LZd5AOKPolGtfIOek3UkDUoAAbas+7ZN8xmPSfjd+F6s6+zJJaiRQOc0MpjFAS9GMZYoL6wzpLS6sM6TDuLbO+T7j8jonu41H0DnTczyIzuHOfdUYDdQ3Psf6l6ChQN3jc2AWEgQoDega62vvXCQIECBAgAABAgRIAQIECBAgQIAAKUCAAAECBAgQIAUIECBAgAABAgRInQYqf8Z/q3iOTIIAZQJdY5XtmoUE/VM/UQCgzt8f+zcAAAAASUVORK5CYII=";

    /// <summary>A small, valid one-page PDF with a line of text (offsets computed so viewers open it cleanly).</summary>
    public static byte[] Pdf(string text)
    {
        var safe = text.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)");
        var content = $"BT /F1 18 Tf 60 760 Td ({safe}) Tj 0 -30 Td /F1 11 Tf (Demo document generated for the School ERP demo.) Tj ET";
        string[] objs =
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"
        ];
        var sb = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objs.Length; i++) { offsets.Add(Encoding.ASCII.GetByteCount(sb.ToString())); sb.Append($"{i + 1} 0 obj\n{objs[i]}\nendobj\n"); }
        var xref = Encoding.ASCII.GetByteCount(sb.ToString());
        sb.Append($"xref\n0 {objs.Length + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) sb.Append($"{o:D10} 00000 n \n");
        sb.Append($"trailer\n<< /Size {objs.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(sb.ToString());
    }

    private sealed record Kid(string First, string Last, Gender Gender, string Cls, string Father, string Mother, string Mobile, string? Email, string? PrevSchool, string Lang = "en");

    internal static async Task SeedAsync(ScopeExtensions.SchoolScope scope, IServiceProvider root, CancellationToken ct)
    {
        var db = scope.Get<AppDbContext>();
        var ctx = scope.Get<ExecutionContextOverride>();
        var admin = await db.Users.Where(u => u.Email == "admin@demo-school.in").Select(u => u.Id).FirstAsync(ct);
        var nowIst = DateTime.UtcNow + Ist;
        var today = DateOnly.FromDateTime(nowIst);
        try
        {
            ctx.ActAs(admin);
            At(nowIst.AddDays(-40));

            // ---- 2027-28 session, set up the way the office would: this year's sections and subjects copied ----
            var current = await db.AcademicSessions.FirstAsync(s => s.IsCurrent, ct);
            var next = new AcademicSession { Name = "2027-28", StartDate = current.StartDate.AddYears(1), EndDate = current.EndDate.AddYears(1) };
            db.AcademicSessions.Add(next);
            await db.SaveChangesAsync(ct);
            await scope.Get<SchoolERP.Application.Configuration.AcademicSessionService>().CopyStructureAsync(next.Id,
                new SchoolERP.Application.Configuration.CopyStructureRequest(current.Id, true, true), ct);

            var classes = await db.Classes.AsNoTracking().ToDictionaryAsync(c => c.Name, c => c.Id, ct);
            var ageOn = new DateOnly(next.StartDate.Year, 3, 31);
            var settings = scope.Get<AdmissionSettingsService>();
            await settings.SaveAsync(new AdmissionSettings(true, null, today.AddDays(-30), today.AddDays(75), ageOn, 500, true, true,
                [
                    new(classes["Nursery"], true, 20, 3, 3), new(classes["LKG"], true, 3, 4, 4), new(classes["UKG"], true, 4, 5, 5), new(classes["Class 1"], true, 12, 6, 6),
                    new(classes["Class 6"], true, 6, null, null), new(classes["Class 9"], true, 4, null, null), new(classes["Class 11"], true, 10, null, null)
                ],
                AdmissionSettings.DefaultDocuments,
                "Fill the form carefully: the details are used for the admission record. Upload the birth certificate and a recent photo; other documents help but are optional. " +
                "The application fee of ₹500 is not refundable. Shortlisted families are called for a short interaction with the child.",
                "फ़ॉर्म ध्यान से भरें: यही विवरण प्रवेश रिकॉर्ड में जाएगा। जन्म प्रमाणपत्र और हाल की फ़ोटो अपलोड करें; बाकी दस्तावेज़ वैकल्पिक हैं। ₹500 का आवेदन शुल्क वापस नहीं होता। चयनित परिवारों को बच्चे के साथ संक्षिप्त बातचीत के लिए बुलाया जाता है।",
                "APP", true, true, true), ct);

            var portal = scope.Get<PublicAdmissionService>();
            var core = scope.Get<AdmissionCoreService>();
            var office = scope.Get<AdmissionOfficeService>();
            var fees = scope.Get<AdmissionFeeService>();
            var hasher = scope.Get<ISecretHasher>();
            var sim = root.GetService<IGatewaySimulator>();
            var siblingMobile = await db.ParentStudentMappings.Where(m => m.Student.FirstName == "Aarav" && m.Student.LastName == "Parent").Select(m => m.Parent.Mobile).FirstAsync(ct);
            var siblingFather = await db.ParentStudentMappings.Where(m => m.Student.FirstName == "Aarav" && m.Student.LastName == "Parent").Select(m => m.Parent.FullName).FirstAsync(ct);

            Kid[] kids =
            [
                new("Ishaan", "Verma", Gender.Male, "Class 1", "Rohit Verma", "Neha Verma", "9876501001", "neha.verma@example.in", "Little Steps Playschool"),
                new("Anaya", "Sharma", Gender.Female, "Nursery", "Vikram Sharma", "Pooja Sharma", "9876501002", "pooja.sharma@example.in", null),
                new("Kabir", "Malhotra", Gender.Male, "Nursery", "Arjun Malhotra", "Ritika Malhotra", "9876501003", null, null),
                new("Myra", "Kapoor", Gender.Female, "Nursery", "Sameer Kapoor", "Anjali Kapoor", "9876501004", "anjali.k@example.in", null, "hi"),
                new("Vivaan", "Gill", Gender.Male, "LKG", "Harpreet Gill", "Simran Gill", "9876501005", "simran.gill@example.in", "Tiny Tots Chandigarh"),
                new("Saanvi", "Bansal", Gender.Female, "LKG", "Amit Bansal", "Ritu Bansal", "9876501006", null, "Tiny Tots Chandigarh"),
                new("Reyansh", "Arora", Gender.Male, "LKG", "Karan Arora", "Megha Arora", "9876501007", "megha.arora@example.in", null),
                new("Kiara", "Sethi", Gender.Female, "LKG", "Nitin Sethi", "Shalini Sethi", "9876501008", null, null, "hi"),
                new("Arjun", "Sandhu", Gender.Male, "LKG", "Gurpreet Sandhu", "Jaspreet Sandhu", "9876501009", null, null),
                new("Aadhya", "Mehta", Gender.Female, "UKG", "Rahul Mehta", "Sneha Mehta", "9876501010", "sneha.mehta@example.in", "Kidzee Zirakpur"),
                new("Dhruv", "Chopra", Gender.Male, "Class 1", "Manish Chopra", "Kavita Chopra", "9876501011", null, "Eurokids Mohali"),
                new("Ira", "Khanna", Gender.Female, "Class 1", "Siddharth Khanna", "Nidhi Khanna", "9876501012", "nidhi.khanna@example.in", "Eurokids Mohali"),
                new("Aryan", "Thakur", Gender.Male, "Class 1", "Rajesh Thakur", "Sunita Thakur", "9876501013", null, null, "hi"),
                new("Pari", "Bedi", Gender.Female, "Class 1", "Gaurav Bedi", "Monika Bedi", "9876501014", null, "Shemrock School"),
                new("Atharv", "Saini", Gender.Male, "Class 6", "Deepak Saini", "Rekha Saini", "9876501015", "deepak.saini@example.in", "Govt. Model School Panchkula"),
                new("Navya", "Grover", Gender.Female, "Class 6", "Sandeep Grover", "Preeti Grover", "9876501016", null, "St. Mary's School"),
                new("Rudra", "Bhatia", Gender.Male, "Class 6", "Vineet Bhatia", "Shweta Bhatia", "9876501017", "vineet.b@example.in", "DAV Public School"),
                new("Avni", "Joshi", Gender.Female, "Class 6", "Prakash Joshi", "Lata Joshi", "9876501018", null, "Kendriya Vidyalaya", "hi"),
                new("Shaurya", "Dhillon", Gender.Male, "Class 9", "Balwinder Dhillon", "Harleen Dhillon", "9876501019", null, "Sacred Heart School"),
                new("Tara", "Ahuja", Gender.Female, "Class 9", "Mohit Ahuja", "Divya Ahuja", "9876501020", "divya.ahuja@example.in", "Bhavan Vidyalaya"),
                new("Krish", "Jain", Gender.Male, "Class 11", "Sunil Jain", "Asha Jain", "9876501021", "sunil.jain@example.in", "Delhi Public School"),
                new("Riya", "Goyal", Gender.Female, "Class 11", "Pankaj Goyal", "Seema Goyal", "9876501022", null, "Strawberry Fields"),
                new("Yash", "Mittal", Gender.Male, "Class 11", "Ajay Mittal", "Kiran Mittal", "9876501023", "ajay.mittal@example.in", "Mount Carmel"),
                new("Sara", "Parent", Gender.Female, "Nursery", siblingFather, "Demo Mother", siblingMobile, null, null),
            ];

            DateOnly Dob(string cls, int i) => ageOn.AddYears(-(cls switch { "Nursery" => 3, "LKG" => 4, "UKG" => 5, "Class 1" => 6, "Class 6" => 11, "Class 9" => 14, _ => 16 }))
                .AddDays(-(5 + i * 23 % 330));

            var apps = new Dictionary<string, AdmissionApplication>();
            var photo = Convert.FromBase64String(AvatarPng);
            for (var i = 0; i < kids.Length; i++)
            {
                var k = kids[i];
                At(nowIst.Date.AddDays(-27 + i).AddHours(9 + i % 9).AddMinutes(i * 7 % 60));
                var form = new ApplicationForm(k.First, k.Last, Dob(k.Cls, i), k.Gender, i % 4 == 0 ? "B+" : i % 4 == 1 ? "O+" : null, null, i % 5 == 0 ? "General" : null,
                    k.Lang == "hi" ? "Hindi" : "Punjabi", $"House {100 + i * 7}, Sector {20 + i % 30}", i % 3 == 0 ? "Mohali" : i % 3 == 1 ? "Chandigarh" : "Zirakpur",
                    i % 3 == 0 ? "160055" : i % 3 == 1 ? "160020" : "140603", k.PrevSchool, k.PrevSchool is null ? null : k.Cls switch { "LKG" => "Nursery", "UKG" => "LKG", "Class 1" => "UKG", "Class 6" => "Class 5", "Class 9" => "Class 8", "Class 11" => "Class 10", _ => null }, k.PrevSchool is null ? null : "CBSE", null, null,
                    [
                        new ApplicantParent("Father", k.Father, k.Mobile, i % 2 == 0 ? k.Email : null, i % 3 == 0 ? "Business" : "Service", "Graduate", true),
                        new ApplicantParent("Mother", k.Mother, null, i % 2 == 1 ? k.Email : null, i % 2 == 0 ? "Teacher" : "Homemaker", "Postgraduate", false)
                    ], k.Lang);
                ApplicationSubmitted r;
                if (i is 8 or 13 or 20)   // walk-ins entered at the office
                {
                    var d = await office.CreateAsync(new OfficeApplicationRequest(classes[k.Cls], form, null, false), ct);
                    r = new ApplicationSubmitted(d.ApplicationNumber, "", "", d.FeeDue, false);
                }
                else r = await portal.ApplyAsync(new PublicApplicationRequest(classes[k.Cls], form, true, null), ct);
                var app = await db.AdmissionApplications.FirstAsync(a => a.ApplicationNumber == r.ApplicationNumber, ct);
                apps[k.First] = app;

                At(nowIst.Date.AddDays(-27 + i).AddHours(10 + i % 9));
                await core.UploadAsync(app, "birth_certificate", new MemoryStream(Pdf($"Birth certificate - {k.First} {k.Last}")), $"birth-certificate-{k.First.ToLower()}.pdf", "application/pdf", 900, null, ct);
                if (i % 5 != 3) await core.UploadAsync(app, "photo", new MemoryStream(photo), $"{k.First.ToLower()}-photo.png", "image/png", photo.Length, null, ct);
                if (i % 3 == 0) await core.UploadAsync(app, "aadhaar", new MemoryStream(Pdf($"Aadhaar (masked) - {k.First} {k.Last}")), "aadhaar-masked.pdf", "application/pdf", 900, null, ct);
                if (k.PrevSchool is not null && i % 2 == 0) await core.UploadAsync(app, "report_card", new MemoryStream(Pdf($"Report card - {k.First} {k.Last}")), "report-card.pdf", "application/pdf", 900, null, ct);

                // Fees: most online through the gateway simulator, some at the counter, a few still due.
                if (i is 5 or 11 or 17 or 22) continue;
                At(nowIst.Date.AddDays(-27 + i).AddHours(12));
                if ((i % 4 == 1 || i is 8 or 13 or 20) && !(i is 4 or 15)) await office.RecordFeeAsync(app.Id, new CounterFeeRequest(500, i % 2 == 0 ? "cash" : "upi", i % 2 == 0 ? null : $"UPI{40021 + i}"), ct);
                else if (sim is not null)
                {
                    db.ChangeTracker.Clear();
                    var fresh = await db.AdmissionApplications.FirstAsync(a => a.Id == app.Id, ct);
                    await fees.StartAsync(fresh, ct);
                    var pay = await db.AdmissionFeePayments.AsNoTracking().Where(p => p.AdmissionApplicationId == app.Id).OrderByDescending(p => p.CreatedAt).FirstAsync(ct);
                    var cfgs = scope.Get<GatewayConfigService>();
                    var creds = cfgs.Credentials((await cfgs.ForAsync(pay.Gateway, ct))!);
                    var (pid, sig) = sim.Complete(pay.Gateway, creds, pay.GatewayOrderId!, i != 4);
                    if (i == 4) { await fees.CheckAsync(pay.Id, pid, "verify", ct); await office.RecordFeeAsync(app.Id, new CounterFeeRequest(500, "cash", null), ct); }   // failed online, then paid in cash
                    else await fees.VerifyAsync(pay.Id, new VerifyRequest(pay.Id, pid, pay.GatewayOrderId, sig), ct);
                }
                db.ChangeTracker.Clear();
            }

            // The demo tracking code (README): APP/2027/0001.
            db.ChangeTracker.Clear();
            var demo = await db.AdmissionApplications.FirstAsync(a => a.Id == apps["Ishaan"].Id, ct);
            demo.TrackingToken = hasher.Hash(AdmissionMath.NormaliseCode(DemoTrackingCode));
            await db.SaveChangesAsync(ct);

            // ---- The desk's work ----
            async Task Do(string kid, string action, string? note, int daysAgo)
            {
                At(nowIst.Date.AddDays(-daysAgo).AddHours(15));
                db.ChangeTracker.Clear();
                await office.DecideAsync(apps[kid].Id, new DecisionRequest(action, note), ct);
            }
            async Task Verify(string kid, int daysAgo)
            {
                At(nowIst.Date.AddDays(-daysAgo).AddHours(11));
                db.ChangeTracker.Clear();
                foreach (var d in await db.AdmissionDocuments.Where(x => x.AdmissionApplicationId == apps[kid].Id).Select(x => x.Id).ToListAsync(ct))
                    await office.ReviewDocumentAsync(apps[kid].Id, d, new DocumentReviewRequest(true, null), ct);
            }

            // Nursery: two offers (one enrolled), the sibling offered.
            await Verify("Anaya", 20); await Do("Anaya", "approve", null, 19);
            await Verify("Kabir", 18); await Do("Kabir", "approve", null, 17);
            await Do("Myra", "review", null, 14);
            await Do("Sara", "approve", "Sibling of a current student.", 3);
            // LKG: three seats, all offered; the rest waitlisted, one withdraws.
            await Verify("Vivaan", 16); await Do("Vivaan", "approve", null, 15);
            await Do("Saanvi", "review", null, 14);
            await office.RecordFeeAsync(apps["Saanvi"].Id, new CounterFeeRequest(500, "cash", null), ct);
            await Do("Saanvi", "approve", null, 13);
            await Do("Reyansh", "approve", null, 12);
            await Do("Kiara", "waitlist", null, 11);
            await Do("Arjun", "waitlist", null, 10);
            // UKG: interaction scheduled.
            At(nowIst.Date.AddDays(-9).AddHours(10)); db.ChangeTracker.Clear();
            await office.InterviewAsync(apps["Aadhya"].Id, new InterviewRequest(DateTime.SpecifyKind(nowIst.Date.AddDays(2).AddHours(10.5) - Ist, DateTimeKind.Utc), "Bring the child; Room 01A, primary block."), ct);
            // Class 1: the demo family's application under review with an interaction; one offered and enrolled; one rejected (age).
            At(nowIst.Date.AddDays(-6).AddHours(10)); db.ChangeTracker.Clear();
            await office.InterviewAsync(apps["Ishaan"].Id, new InterviewRequest(DateTime.SpecifyKind(nowIst.Date.AddDays(3).AddHours(11) - Ist, DateTimeKind.Utc), "Primary block reception."), ct);
            await Verify("Dhruv", 15); await Do("Dhruv", "approve", null, 14);
            await Do("Aryan", "reject", "The child could not attend the interaction on either of the dates offered.", 9);
            At(nowIst.Date.AddDays(-8).AddHours(12)); db.ChangeTracker.Clear();
            var ira = await db.AdmissionDocuments.Where(d => d.AdmissionApplicationId == apps["Ira"].Id && d.DocumentType == "birth_certificate").Select(d => d.Id).FirstAsync(ct);
            await office.ReviewDocumentAsync(apps["Ira"].Id, ira, new DocumentReviewRequest(false, "The scan is cut off at the bottom; please upload the full page"), ct);
            // Class 6: offers, a rejection, one withdrawn by the family.
            await Verify("Atharv", 12); await Do("Atharv", "approve", null, 11);
            await Do("Rudra", "review", null, 7);
            await Do("Navya", "reject", "The Class 6 entrance assessment was not cleared this time.", 6);
            At(nowIst.Date.AddDays(-5).AddHours(18)); db.ChangeTracker.Clear();
            var avni = await db.AdmissionApplications.FirstAsync(a => a.Id == apps["Avni"].Id, ct);
            avni.Status = AdmissionStatus.Withdrawn; avni.DecidedAt = DateTime.UtcNow;
            scope.Get<AdmissionTimeline>().Add(avni.Id, "status", "Application withdrawn by the family.", true, null);
            await db.SaveChangesAsync(ct);
            // Class 11: one offered.
            await Do("Krish", "approve", null, 4);

            // Enrolments (sections of 2027-28).
            foreach (var (kid, cls, daysAgo) in new[] { ("Anaya", "Nursery", 8), ("Dhruv", "Class 1", 5) })
            {
                At(nowIst.Date.AddDays(-daysAgo).AddHours(12));
                db.ChangeTracker.Clear();
                var section = await db.Sections.Where(s => s.AcademicSessionId == next.Id && s.ClassId == classes[cls]).OrderBy(s => s.Name).Select(s => s.Id).FirstAsync(ct);
                await office.EnrolAsync(apps[kid].Id, new EnrolRequest(section, next.StartDate, null, null, null, null), ct);
            }

            // ---- Enquiries ----
            var desk = scope.Get<EnquiryService>();
            (string Student, string Parent, string Mobile, string? Cls, string Source, int DaysAgo, string? Status, string? Note, int? FollowIn)[] enq =
            [
                ("Advik", "Rakesh Kumar", "9811100101", "Nursery", "phone", 2, null, null, 0),
                ("Meher", "Inderjit Kaur", "9811100102", "LKG", "walk-in", 3, "Contacted", "Explained fees; will apply after visiting.", 2),
                ("Ayaan", "Faizal Khan", "9811100103", "Class 1", "website", 5, "Contacted", "Asked about transport from Zirakpur.", -1),
                ("Ishita", "Manoj Rana", "9811100104", "Class 6", "referral", 6, null, null, -2),
                ("Lakshya", "Pawan Yadav", "9811100105", "Class 9", "phone", 8, "Closed", null, null),
                ("Zoya", "Imran Ali", "9811100106", "UKG", "event", 9, "Contacted", "Met at the open house; sent the portal link.", 5),
                ("Om", "Sachin Tiwari", "9811100107", "Class 11", "website", 1, null, null, 1),
                ("Tanvi", "Rajiv Bhalla", "9811100108", "Nursery", "walk-in", 12, "Contacted", "Visiting with the child on Saturday.", 0),
                ("Parth", "Naresh Goel", "9811100109", "Class 6", "phone", 14, "Closed", null, null),
                ("Jiya", "Kuldeep Singh", "9811100110", null, "website", 0, null, null, 0),
            ];
            foreach (var e in enq)
            {
                At(nowIst.Date.AddDays(-e.DaysAgo).AddHours(10.25));
                var v = await desk.CreateAsync(new SaveEnquiryRequest(e.Student, e.Parent, e.Mobile, null, e.Cls is null ? null : classes[e.Cls], e.Cls is null ? "Not sure" : null,
                    e.Source == "website" ? "Please share the fee structure and transport routes." : null, e.Source, today.AddDays(e.FollowIn ?? 0)), ct);
                if (e.Status is not null)
                {
                    At(nowIst.Date.AddDays(-e.DaysAgo).AddHours(16));
                    await desk.FollowUpAsync(v.Id, new FollowUpRequest(e.Status, e.Note, e.FollowIn is { } f ? today.AddDays(f) : null,
                        e.Status == "Closed" ? (e.DaysAgo > 10 ? "Chose a school closer to home." : "Not interested this year.") : null), ct);
                }
            }
            // An enquiry that became an application at the desk.
            At(nowIst.Date.AddDays(-4).AddHours(11));
            var conv = await desk.CreateAsync(new SaveEnquiryRequest("Nikhil", "Ashok Pandey", "9811100111", null, classes["Class 9"], null, null, "walk-in", today), ct);
            At(nowIst.Date.AddDays(-2).AddHours(12));
            await office.CreateAsync(new OfficeApplicationRequest(classes["Class 9"], new ApplicationForm("Nikhil", "Pandey", new DateOnly(next.StartDate.Year - 15, 5, 12), Gender.Male, null, null, null,
                "Hindi", "Flat 12, Green Enclave", "Zirakpur", "140603", "Govt. Senior Secondary School", "Class 8", "PSEB", null, null,
                [new ApplicantParent("Father", "Ashok Pandey", "9811100111", null, "Service", null, true)], "hi"), conv.Id, true), ct);
        }
        finally
        {
            SystemClock.SeedOverride.Value = null;
            ctx.ActAs(null);
        }
    }
}
