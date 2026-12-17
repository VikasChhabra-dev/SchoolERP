using System.Text;
using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Application.Communication;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Infrastructure.Persistence;

/// <summary>
/// Demo communication, written through the real services: SMS (MSG91) and email (SMTP) on the development simulator,
/// WhatsApp set up but off; phones for the demo parent, teacher and student; a whole-school circular needing
/// acknowledgement (with a PDF, also by SMS), a sports-day notice, a teacher's notice to Class 6 A, one scheduled for
/// tomorrow morning and a draft; a conversation between the demo parent and teacher, a resolved complaint to the principal,
/// a meeting request waiting for the teacher and last week's meeting with notes. The dispatcher then delivers everything.
/// </summary>
internal static class CommunicationDemoSeeder
{
    private static readonly TimeSpan Ist = TimeSpan.FromHours(5.5);
    private static void At(DateTime localIst) => SystemClock.SeedOverride.Value = DateTime.SpecifyKind(localIst - Ist, DateTimeKind.Utc);

    public static async Task SeedAsync(ScopeExtensions.SchoolScope scope, CancellationToken ct)
    {
        if (scope.Get<MessagingOptions>() is not { SimulatorEnabled: true }) return;
        var db = scope.Get<AppDbContext>();
        var ctx = scope.Get<ExecutionContextOverride>();
        var users = await db.Users.Where(u => u.Email != null).ToDictionaryAsync(u => u.Email!, u => u.Id, ct);
        Guid admin = users["admin@demo-school.in"], principal = users["principal@demo-school.in"], teacherUser = users["teacher@demo-school.in"],
             parentUser = users["parent@demo-school.in"], studentUser = users["student@demo-school.in"];
        var nowIst = DateTime.UtcNow + Ist;
        try
        {
            // Providers and rules.
            ctx.ActAs(admin);
            At(nowIst.AddDays(-10));
            var channels = scope.Get<ChannelConfigService>();
            await channels.SaveAsync(NotificationChannel.Sms, new SaveChannelConfigRequest(true, "msg91", "sim_DEMOSC", null, "sim-msg91-authkey",
                new Dictionary<string, string> { ["templateId"] = "sim-flow-template", ["otpTemplateId"] = "sim-otp-template", ["variable"] = "var" }), ct);
            await channels.SaveAsync(NotificationChannel.Email, new SaveChannelConfigRequest(true, "smtp", "office@demo-school.in", "office@demo-school.in", "sim-smtp-password",
                new Dictionary<string, string> { ["host"] = "simulator", ["port"] = "587", ["fromName"] = "Demo Public School" }), ct);
            await channels.SaveAsync(NotificationChannel.WhatsApp, new SaveChannelConfigRequest(false, "meta-whatsapp", "sim_1098765432", null, "sim-whatsapp-token",
                new Dictionary<string, string> { ["templateName"] = "school_notice", ["language"] = "en" }), ct);
            await channels.TestAsync(NotificationChannel.Sms, "9000000006", ct);
            await scope.Get<NotificationSettingsService>().SaveAsync(NotificationSettings.Default with { SmsSignature = "Demo Public School" }, ct);

            // Phones with the app (Expo push tokens).
            foreach (var (user, token, platform) in new[] { (parentUser, "ExponentPushToken[demo-parent-phone]", "android"), (teacherUser, "ExponentPushToken[demo-teacher-phone]", "android"),
                         (studentUser, "ExponentPushToken[demo-student-phone]", "ios") })
                db.DeviceTokens.Add(new DeviceToken { UserId = user, Token = token, Platform = platform, LastSeenAt = DateTime.UtcNow });
            await db.SaveChangesAsync(ct);

            var notices = scope.Get<AnnouncementService>();
            var classes = await db.Classes.OrderBy(c => c.DisplayOrder).Select(c => new { c.Id, c.Name }).ToListAsync(ct);
            var sixA = await db.Sections.Where(s => s.Class.Name == "Class 6" && s.Name == "A" && s.AcademicSession.IsCurrent).Select(s => s.Id).FirstAsync(ct);

            // 1. Whole-school circular, acknowledgement needed, PDF attached, also by SMS — three days ago.
            ctx.ActAs(principal);
            At(nowIst.Date.AddDays(-3).AddHours(10));
            var circular = await notices.CreateAsync(new SaveAnnouncementRequest("Winter break and new school timings",
                "Dear parents,\n\nThe school will remain closed for winter break from 25 December to 3 January. Classes resume on Monday, 4 January.\n\n"
                + "From 4 January school will run from 8:30 am to 2:30 pm until the end of January because of the cold mornings. The school bus will reach every stop 30 minutes later than now.\n\n"
                + "Please read the attached circular and acknowledge it in the app.\n\nPrincipal", AudienceType.School, null, ["parents", "students", "staff"], true, true, false, ["sms"], null), ct);
            await notices.AttachAsync(circular.Id, new MemoryStream(Pdf("Winter break and revised timings")), "winter-break-circular.pdf", "application/pdf", Pdf("Winter break and revised timings").Length, ct);
            await notices.PublishAsync(circular.Id, new ScheduleRequest(null), ct);

            // 2. Sports day notice for parents and students of Classes 1–12 — yesterday.
            At(nowIst.Date.AddDays(-1).AddHours(9));
            var sports = await notices.CreateAsync(new SaveAnnouncementRequest("Annual Sports Day on 12 December",
                "Our Annual Sports Day is on Saturday, 12 December, on the school ground from 9 am. Students should come in the house T-shirt with white shoes. Parents are welcome; seating is near the pavilion.",
                AudienceType.Class, classes.Skip(3).Select(c => c.Id).ToList(), ["parents", "students"], false, false, false, null, null), ct);
            await notices.PublishAsync(sports.Id, new ScheduleRequest(null), ct);

            // 3. The demo teacher's notice to Class 6 A — this morning.
            ctx.ActAs(teacherUser);
            At(nowIst.Date.AddHours(8));
            var test = await notices.CreateAsync(new SaveAnnouncementRequest("Maths unit test on Friday",
                "Class 6 A will have a Maths unit test on Friday on Chapter 5 (Fractions and decimals). Please help your child revise the exercises done in class.",
                AudienceType.Section, [sixA], ["parents", "students"], false, false, false, null, null), ct);
            await notices.PublishAsync(test.Id, new ScheduleRequest(null), ct);

            // 4. Scheduled for tomorrow 8 am, and 5. a draft.
            ctx.ActAs(principal);
            At(nowIst.AddMinutes(-30));
            var ptm = await notices.CreateAsync(new SaveAnnouncementRequest("Parent-teacher meeting on 19 December",
                "The parent-teacher meeting for all classes is on Saturday, 19 December, from 9 am to 12 noon. You can also ask for a separate meeting with a teacher in the app.",
                AudienceType.School, null, ["parents"], false, false, false, null, null), ct);
            await notices.PublishAsync(ptm.Id, new ScheduleRequest(DateTime.SpecifyKind(nowIst.Date.AddDays(1).AddHours(8) - Ist, DateTimeKind.Utc)), ct);
            await notices.CreateAsync(new SaveAnnouncementRequest("Fee concession applications for 2027-28",
                "Applications for fee concessions (sibling, merit and need-based) for the next session open on 1 February.", AudienceType.School, null, ["parents"], true, false, false, null, null), ct);

            // Some recipients have read and acknowledged the circular (not the demo parent, so the app shows it as new).
            var rows = await db.AnnouncementRecipients.Where(r => r.AnnouncementId == circular.Id && r.UserId != parentUser).OrderBy(r => r.Id).ToListAsync(ct);
            for (var i = 0; i < rows.Count; i++)
            {
                if (i % 10 < 6) rows[i].ReadAt = DateTime.UtcNow.AddDays(-3).AddHours(2 + i % 30);
                if (i % 10 < 4) rows[i].AcknowledgedAt = rows[i].ReadAt?.AddMinutes(3);
            }
            foreach (var r in await db.AnnouncementRecipients.Where(r => r.AnnouncementId == sports.Id && r.UserId != parentUser).OrderBy(r => r.Id).Take(120).ToListAsync(ct))
                r.ReadAt = DateTime.UtcNow.AddHours(-20);
            await db.SaveChangesAsync(ct);

            // Conversations.
            var messaging = scope.Get<MessagingService>();
            var aarav = await db.Students.Where(s => s.FirstName == "Aarav" && s.LastName == "Parent").Select(s => s.Id).FirstAsync(ct);
            ctx.ActAs(parentUser);
            At(nowIst.Date.AddDays(-2).AddHours(19));
            var t1 = await messaging.StartAsync(new StartThreadRequest(teacherUser, aarav, "Help with fractions homework", "Request",
                "Good evening ma'am. Aarav is finding the fractions homework difficult, especially adding unlike fractions. Could you suggest how we can help him at home?"), ct);
            ctx.ActAs(teacherUser);
            At(nowIst.Date.AddDays(-1).AddHours(15));
            await messaging.OpenAsync(t1.Id, ct);
            await messaging.SendAsync(t1.Id, "Thank you for letting me know. Please ask him to first make the denominators equal using the LCM, as we practised in class. I'll give him a few extra worksheets tomorrow and check them on Friday.", null, ct);
            ctx.ActAs(parentUser);
            At(nowIst.Date.AddDays(-4).AddHours(8));
            var t2 = await messaging.StartAsync(new StartThreadRequest(principal, aarav, "School bus late in the mornings", "Complaint",
                "Route 3 bus has been 20 minutes late for three days this week. The children reach school after assembly."), ct);
            ctx.ActAs(principal);
            At(nowIst.Date.AddDays(-4).AddHours(12));
            await messaging.OpenAsync(t2.Id, ct);
            await messaging.SendAsync(t2.Id, "I'm sorry for the trouble. The driver of Route 3 was on leave and a substitute was driving. The regular driver is back from today and the bus will be on time.", null, ct);
            await messaging.ResolveAsync(t2.Id, true, ct);
            ctx.ActAs(parentUser);
            At(nowIst.Date.AddDays(-4).AddHours(13));
            await messaging.OpenAsync(t2.Id, ct);

            // Meetings: a request waiting for the teacher, and last week's meeting with notes.
            var parentId = await db.Parents.Where(p => p.UserId == parentUser).Select(p => p.Id).FirstAsync(ct);
            var teacherId = await db.Teachers.Where(t => t.UserId == teacherUser).Select(t => t.Id).FirstAsync(ct);
            At(nowIst.AddHours(-3));
            var nextWeek = nowIst.Date.AddDays(3);
            while (nextWeek.DayOfWeek is DayOfWeek.Sunday) nextWeek = nextWeek.AddDays(1);
            await scope.Get<MeetingService>().RequestAsync(new RequestMeetingRequest(aarav, teacherId, null, DateTime.SpecifyKind(nextWeek.AddHours(14) - Ist, DateTimeKind.Utc), 15, "InPerson",
                "To discuss Aarav's progress in Maths and how to help him prepare for the half-yearly exams."), ct);
            db.ParentTeacherMeetings.Add(new ParentTeacherMeeting
            {
                StudentId = aarav, ParentId = parentId, TeacherId = teacherId, ScheduledAt = DateTime.SpecifyKind(nowIst.Date.AddDays(-6).AddHours(13).AddMinutes(30) - Ist, DateTimeKind.Utc),
                DurationMinutes = 15, Mode = "Phone", Status = "Done", RequestedByUserId = teacherUser, Agenda = "Attendance after the Diwali break",
                Notes = "Discussed Aarav's three absences after the Diwali break; he had a viral fever. Parent will send a medical note. He is catching up well in class."
            });
            await db.SaveChangesAsync(ct);
        }
        finally
        {
            SystemClock.SeedOverride.Value = null;
            ctx.ActAs(null);
        }

        // Deliver everything that isn't held by quiet hours.
        var dispatcher = scope.Get<NotificationDispatcher>();
        for (var i = 0; i < 20; i++) if ((await dispatcher.RunAsync(200, ct)) is { Sent: 0, Failed: 0, Skipped: 0, Retrying: 0 }) break;
    }

    /// <summary>A tiny one-page PDF with a line of text, for demo attachments.</summary>
    private static byte[] Pdf(string text)
    {
        var content = $"BT /F1 18 Tf 72 760 Td ({text.Replace("(", "").Replace(")", "")}) Tj ET";
        var objects = new[]
        {
            "<< /Type /Catalog /Pages 2 0 R >>", "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream", "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
        };
        var sb = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Length; i++) { offsets.Add(Encoding.ASCII.GetByteCount(sb.ToString())); sb.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n"); }
        var xref = Encoding.ASCII.GetByteCount(sb.ToString());
        sb.Append($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) sb.Append($"{o:D10} 00000 n \n");
        sb.Append($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF");
        return Encoding.ASCII.GetBytes(sb.ToString());
    }
}
