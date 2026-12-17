using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SchoolERP.Application.Common;
using SchoolERP.Application.Communication;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;
using SchoolERP.Infrastructure.Messaging;
using SchoolERP.Infrastructure.Persistence;

namespace SchoolERP.Tests.Integration;

/// <summary>
/// Phase 12 against the demo school: SMS (MSG91) and email (SMTP) run on the development simulator, WhatsApp is set up but
/// off; the demo parent, teacher and student have the app; the seed has three published notices, one scheduled, one draft,
/// two conversations and two meetings.
/// </summary>
public class CommunicationTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private const string Demo = "DEMO";
    private static readonly System.Text.Json.JsonSerializerOptions J = ApiFactory.Json;

    private static async Task<T> Ok<T>(Task<HttpResponseMessage> call)
    {
        var res = await call;
        Assert.True(res.IsSuccessStatusCode, $"{(int)res.StatusCode}: {await res.Content.ReadAsStringAsync()}");
        return (await res.Content.ReadFromJsonAsync<T>(J))!;
    }

    private static async Task<(HttpStatusCode Code, string Body)> Fail(Task<HttpResponseMessage> call)
    {
        var res = await call;
        return (res.StatusCode, await res.Content.ReadAsStringAsync());
    }

    private async Task<Guid> SchoolAsync()
    {
        using var scope = api.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ExecutionContextOverride>().RunAsSystem();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Schools.IgnoreQueryFilters().Where(s => s.Code == Demo).Select(s => s.Id).FirstAsync();
    }

    /// <summary>Runs work in a fresh scope of the demo school (system context).</summary>
    private async Task<T> InSchoolAsync<T>(Func<ScopeExtensions.SchoolScope, Task<T>> work)
    {
        using var s = api.Services.CreateScopeForSchool(await SchoolAsync());
        return await work(s);
    }

    private Task<Guid> UserAsync(string email) => InSchoolAsync(s => s.Get<AppDbContext>().Users.Where(u => u.Email == email).Select(u => u.Id).FirstAsync());

    private MessagingSimulatorStore Sim => api.Services.GetRequiredService<MessagingSimulatorStore>();

    /// <summary>Sends everything that's due.</summary>
    private Task<NotificationDispatcher.RunResult> DispatchAsync() => InSchoolAsync(s => s.Get<NotificationDispatcher>().RunAsync(500, CancellationToken.None));

    /// <summary>Queues a notice and saves it (callers of the queue save with their own changes).</summary>
    private Task<int> QueueAsync(IEnumerable<Guid> users, Notice notice, NoticeOptions options) => InSchoolAsync(async s =>
    {
        var n = await s.Get<NotificationQueue>().AddAsync(users, notice, options, CancellationToken.None);
        await s.Get<AppDbContext>().SaveChangesAsync();
        return n;
    });

    private static Notice TestNotice(string type, string key) => new(type, "Test " + key, "Body " + key, "परीक्षण " + key, "विवरण " + key, new { key });

    private Task<List<NotificationLog>> LogsAsync(string key) => InSchoolAsync(s =>
    {
        var data = System.Text.Json.JsonSerializer.Serialize(new { key });
        return s.Get<AppDbContext>().NotificationLogs.Include(l => l.Notification).Where(l => l.Notification.DataJson == data).ToListAsync();
    });

    private async Task<Guid> SixAAsync() => await InSchoolAsync(s => s.Get<AppDbContext>().Sections
        .Where(x => x.Class.Name == "Class 6" && x.Name == "A" && x.AcademicSession.IsCurrent).Select(x => x.Id).FirstAsync());

    // ---------------- providers ----------------

    [Fact]
    public async Task Channels_keep_secrets_write_only_validate_providers_and_send_tests()
    {
        var admin = await api.ClientForAsync(Demo, "admin@demo-school.in");
        var res = await admin.GetAsync("/api/v1/notifications/channels");
        var raw = await res.Content.ReadAsStringAsync();
        Assert.DoesNotContain("sim-msg91-authkey", raw);
        var list = (await res.Content.ReadFromJsonAsync<List<ChannelConfigView>>(J))!;
        var sms = list.Single(c => c.Channel == NotificationChannel.Sms);
        Assert.True(sms is { Configured: true, IsEnabled: true, Provider: "msg91", IsSimulator: true });
        Assert.NotNull(sms.SecretHint);
        Assert.False(list.Single(c => c.Channel == NotificationChannel.WhatsApp).IsEnabled);
        var stored = await InSchoolAsync(s => s.Get<AppDbContext>().MessagingChannelConfigs.Where(c => c.Channel == NotificationChannel.Sms).Select(c => c.EncryptedSecret).FirstAsync());
        Assert.DoesNotContain("sim-msg91-authkey", stored);

        // MSG91 needs a DLT flow template.
        var (code, body) = await Fail(admin.PutAsJsonAsync("/api/v1/notifications/channels/Sms",
            new SaveChannelConfigRequest(true, "msg91", "sim_DEMOSC", null, null, new Dictionary<string, string> { ["otpTemplateId"] = "x" }), J));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, code);
        Assert.Contains("template", body, StringComparison.OrdinalIgnoreCase);

        // Saving without a secret keeps the stored one; a test SMS goes through the simulator.
        await Ok<List<ChannelConfigView>>(admin.PutAsJsonAsync("/api/v1/notifications/channels/Sms",
            new SaveChannelConfigRequest(true, "msg91", "sim_DEMOSC", null, null, sms.Settings), J));
        list = await Ok<List<ChannelConfigView>>(admin.PostAsJsonAsync("/api/v1/notifications/channels/Sms/test", new TestChannelRequest("98765 43210"), J));
        Assert.StartsWith("OK", list.Single(c => c.Channel == NotificationChannel.Sms).LastTestResult);
        Assert.Contains(Sim.All, m => m.Channel == "sms" && m.To == "919876543210" && m.Text.Contains("working"));
        list = await Ok<List<ChannelConfigView>>(admin.PostAsJsonAsync("/api/v1/notifications/channels/Sms/test", new TestChannelRequest("9876500000"), J));
        Assert.StartsWith("Failed", list.Single(c => c.Channel == NotificationChannel.Sms).LastTestResult);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Fail(admin.PostAsJsonAsync("/api/v1/notifications/channels/Sms/test", new TestChannelRequest("12345"), J))).Code);

        // Email test lands in the simulator outbox.
        list = await Ok<List<ChannelConfigView>>(admin.PostAsJsonAsync("/api/v1/notifications/channels/Email/test", new TestChannelRequest("someone@example.com"), J));
        Assert.StartsWith("OK", list.Single(c => c.Channel == NotificationChannel.Email).LastTestResult);

        var teacher = await api.ClientForAsync(Demo, "teacher@demo-school.in");
        Assert.Equal(HttpStatusCode.Forbidden, (await Fail(teacher.GetAsync("/api/v1/notifications/channels"))).Code);
        Assert.Equal(HttpStatusCode.Forbidden, (await Fail(teacher.PutAsJsonAsync("/api/v1/notifications/channels/Sms", new SaveChannelConfigRequest(false, "msg91", null, null, null, null), J))).Code);
    }

    // ---------------- queue ----------------

    [Fact]
    public async Task Queue_follows_category_rules_extra_channels_and_quiet_hours()
    {
        var parent = await UserAsync("parent@demo-school.in");
        var before = await InSchoolAsync(s => s.Get<NotificationSettingsService>().GetAsync(CancellationToken.None));
        var nowIst = DateTime.UtcNow + TimeSpan.FromHours(5.5);
        try
        {
            await InSchoolAsync(s => s.Get<NotificationSettingsService>().SaveAsync(before with
            {
                QuietFrom = nowIst.AddHours(-1).ToString("HH:mm"), QuietTo = nowIst.AddHours(1).ToString("HH:mm")
            }, CancellationToken.None));

            // Fees: push and email by rule, SMS added for this notice; push and SMS wait for the end of quiet hours, email doesn't.
            var added = await QueueAsync([parent], TestNotice("FEE_DUE", "quiet"), new NoticeOptions([NotificationChannel.Sms], false, false));
            Assert.Equal(1, added);
            var logs = await LogsAsync("quiet");
            Assert.Equal([NotificationChannel.Push, NotificationChannel.Sms, NotificationChannel.Email], logs.Select(l => l.Channel).Order());
            foreach (var l in logs.Where(l => l.Channel != NotificationChannel.Email))
                Assert.InRange(l.NextAttemptAt!.Value, DateTime.UtcNow.AddMinutes(50), DateTime.UtcNow.AddMinutes(61));
            Assert.Null(logs.Single(l => l.Channel == NotificationChannel.Email).NextAttemptAt);
            Assert.Equal("919000000006", logs.Single(l => l.Channel == NotificationChannel.Sms).Destination);

            // The same notice again is not repeated; an urgent one isn't held.
            Assert.Equal(0, await QueueAsync([parent], TestNotice("FEE_DUE", "quiet"), NoticeOptions.Default));
            await QueueAsync([parent], TestNotice("FEE_DUE", "urgent"), new NoticeOptions(null, true, false));
            Assert.All(await LogsAsync("urgent"), l => Assert.Null(l.NextAttemptAt));

            // WhatsApp is off, so it is never queued even when asked for; homework goes by push only.
            await QueueAsync([parent], TestNotice("HOMEWORK_ASSIGNED", "wa"), new NoticeOptions([NotificationChannel.WhatsApp], true, false));
            Assert.Equal([NotificationChannel.Push], (await LogsAsync("wa")).Select(l => l.Channel));
        }
        finally
        {
            await InSchoolAsync(s => s.Get<NotificationSettingsService>().SaveAsync(before, CancellationToken.None));
            await InSchoolAsync(s => s.Get<AppDbContext>().NotificationLogs.Where(l => l.Notification.DataJson.Contains("\"key\"") && l.Status == DeliveryStatus.Queued)
                .ExecuteUpdateAsync(u => u.SetProperty(l => l.Status, DeliveryStatus.Skipped)));
        }
    }

    // ---------------- dispatcher ----------------

    [Fact]
    public async Task Dispatcher_sends_on_every_channel_retries_and_prunes_dead_phones()
    {
        var admin = await api.ClientForAsync(Demo, "admin@demo-school.in");
        Guid parent = await UserAsync("parent@demo-school.in"), principal = await UserAsync("principal@demo-school.in"), office = await UserAsync("admin@demo-school.in"),
             teacher = await UserAsync("teacher@demo-school.in");
        await DispatchAsync();

        // A failed SMS is retried after a minute, then goes through.
        Sim.FailNext = true;
        await QueueAsync([office], TestNotice("GENERAL_TEST", "retry"), new NoticeOptions([NotificationChannel.Sms], true, false));
        var r = await DispatchAsync();
        Assert.Equal(1, r.Retrying);
        var smsLog = (await LogsAsync("retry")).Single(l => l.Channel == NotificationChannel.Sms);
        Assert.Equal((DeliveryStatus.Queued, 1), (smsLog.Status, smsLog.Attempts));
        Assert.InRange(smsLog.NextAttemptAt!.Value, DateTime.UtcNow.AddSeconds(30), DateTime.UtcNow.AddMinutes(2));
        Assert.NotNull(smsLog.Error);
        Assert.Equal(DeliveryStatus.Skipped, (await LogsAsync("retry")).Single(l => l.Channel == NotificationChannel.Push).Status);   // admin has no phone
        await InSchoolAsync(s => s.Get<AppDbContext>().NotificationLogs.Where(l => l.Id == smsLog.Id).ExecuteUpdateAsync(u => u.SetProperty(l => l.NextAttemptAt, DateTime.UtcNow.AddMinutes(-1))));
        await DispatchAsync();
        smsLog = (await LogsAsync("retry")).Single(l => l.Channel == NotificationChannel.Sms);
        Assert.Equal((DeliveryStatus.Sent, 2), (smsLog.Status, smsLog.Attempts));
        Assert.StartsWith("sim-msg91", smsLog.ProviderMessageId);

        // Every channel at once: WhatsApp switched on, the parent has a second phone that is about to lose the app,
        // the principal's only phone is no longer registered.
        await Ok<List<ChannelConfigView>>(admin.PutAsJsonAsync("/api/v1/notifications/channels/WhatsApp", new SaveChannelConfigRequest(true, "meta-whatsapp", "sim_1098765432", null, null,
            new Dictionary<string, string> { ["templateName"] = "school_notice", ["language"] = "en" }), J));
        await InSchoolAsync(async s =>
        {
            var db = s.Get<AppDbContext>();
            db.DeviceTokens.Add(new DeviceToken { UserId = parent, Token = "ExponentPushToken[Gone-parent-tablet]", Platform = "android", LastSeenAt = DateTime.UtcNow });
            db.DeviceTokens.Add(new DeviceToken { UserId = principal, Token = "ExponentPushToken[Invalid-principal]", Platform = "ios", LastSeenAt = DateTime.UtcNow });
            return await db.SaveChangesAsync();
        });
        try
        {
            await QueueAsync([parent, principal], TestNotice("GENERAL_TEST", "all"),
                new NoticeOptions([NotificationChannel.Sms, NotificationChannel.Email, NotificationChannel.WhatsApp], true, false));
            await DispatchAsync();
            var logs = await LogsAsync("all");
            Assert.Equal(8, logs.Count);
            var parentPush = logs.Single(l => l.Channel == NotificationChannel.Push && l.Notification.UserId == parent);
            Assert.Equal(DeliveryStatus.Sent, parentPush.Status);
            Assert.Equal(2, parentPush.ProviderMessageId!.Split(';').Length);
            var principalPush = logs.Single(l => l.Channel == NotificationChannel.Push && l.Notification.UserId == principal);
            Assert.Equal(DeliveryStatus.Skipped, principalPush.Status);
            Assert.All(logs.Where(l => l.Channel != NotificationChannel.Push), l => Assert.Equal(DeliveryStatus.Sent, l.Status));
            Assert.Contains(Sim.All, m => m.Channel == "whatsapp" && m.To == "919000000006" && m.Text.StartsWith("Test all"));
            Assert.Contains(Sim.All, m => m.Channel == "sms" && m.To == "919000000002" && m.Text.Contains("Body all"));
            Assert.False(await InSchoolAsync(s => s.Get<AppDbContext>().DeviceTokens.AnyAsync(d => d.Token == "ExponentPushToken[Invalid-principal]")));

            // Fifteen minutes later the receipts arrive: delivered to the phone, the tablet's token is removed.
            await InSchoolAsync(s => s.Get<AppDbContext>().NotificationLogs.Where(l => l.Id == parentPush.Id).ExecuteUpdateAsync(u => u.SetProperty(l => l.ReceiptCheckAt, DateTime.UtcNow.AddMinutes(-1))));
            Assert.True(await InSchoolAsync(s => s.Get<NotificationDispatcher>().CheckReceiptsAsync(100, CancellationToken.None)) >= 1);
            parentPush = (await LogsAsync("all")).Single(l => l.Id == parentPush.Id);
            Assert.Equal(DeliveryStatus.Delivered, parentPush.Status);
            Assert.NotNull(parentPush.DeliveredAt);
            var tokens = await InSchoolAsync(s => s.Get<AppDbContext>().DeviceTokens.Where(d => d.UserId == parent).Select(d => d.Token).ToListAsync());
            Assert.Equal(["ExponentPushToken[demo-parent-phone]"], tokens);

            // The daily SMS limit stops further SMS for the day.
            var settings = await InSchoolAsync(s => s.Get<NotificationSettingsService>().GetAsync(CancellationToken.None));
            await InSchoolAsync(s => s.Get<NotificationSettingsService>().SaveAsync(settings with { SmsDailyLimit = 1 }, CancellationToken.None));
            await QueueAsync([teacher], TestNotice("GENERAL_TEST", "limit"), new NoticeOptions([NotificationChannel.Sms], true, false));
            await DispatchAsync();
            var limited = (await LogsAsync("limit")).Single(l => l.Channel == NotificationChannel.Sms);
            Assert.Equal(DeliveryStatus.Skipped, limited.Status);
            Assert.Contains("limit", limited.Error);
            await InSchoolAsync(s => s.Get<NotificationSettingsService>().SaveAsync(settings, CancellationToken.None));

            // An unknown push token from an old app version is skipped with a hint.
            await InSchoolAsync(async s =>
            {
                var db = s.Get<AppDbContext>();
                db.DeviceTokens.Add(new DeviceToken { UserId = office, Token = "fcm-native-token-from-old-app", Platform = "android", LastSeenAt = DateTime.UtcNow });
                return await db.SaveChangesAsync();
            });
            await QueueAsync([office], TestNotice("GENERAL_TEST", "old-app"), new NoticeOptions(null, true, false));
            await DispatchAsync();
            Assert.Contains("needs an update", (await LogsAsync("old-app")).Single().Error);
        }
        finally
        {
            await admin.PutAsJsonAsync("/api/v1/notifications/channels/WhatsApp", new SaveChannelConfigRequest(false, "meta-whatsapp", "sim_1098765432", null, null,
                new Dictionary<string, string> { ["templateName"] = "school_notice", ["language"] = "en" }), J);
            await InSchoolAsync(s => s.Get<AppDbContext>().DeviceTokens.Where(d => d.Token == "fcm-native-token-from-old-app").ExecuteDeleteAsync());
        }
    }

    [Fact]
    public async Task Login_codes_go_by_sms_and_email_through_the_school_providers()
    {
        var school = await SchoolAsync();
        var sender = new ChannelOtpSender(api.Services, api.Services.GetRequiredService<IConfiguration>(), NullLogger<ChannelOtpSender>.Instance);
        await sender.SendAsync(school, "9000000006", "482915", "login", CancellationToken.None);
        Assert.True(Sim.All.Any(m => m.Channel == "sms" && m.To == "919000000006" && m.Text == "OTP 482915"), string.Join("\n", Sim.All.Select(m => $"{m.Channel} {m.To} {m.Text}")));

        var outbox = Path.Combine(AppContext.BaseDirectory, "storage", "outbox");
        var started = DateTime.UtcNow.AddSeconds(-1);
        await sender.SendAsync(school, "parent@demo-school.in", "771204", "login", CancellationToken.None);
        var candidates = new[] { outbox, Path.Combine(Directory.GetCurrentDirectory(), "storage", "outbox") }.Where(Directory.Exists)
            .SelectMany(d => Directory.GetFiles(d, "*.eml")).Where(f => File.GetLastWriteTimeUtc(f) >= started).ToList();
        Assert.Contains(candidates, f => PlainText(File.ReadAllText(f)).Contains("Your login code is 771204"));
    }

    /// <summary>The base64 text/plain part of a pickup-directory email.</summary>
    private static string PlainText(string eml)
    {
        var start = eml.IndexOf("Content-Transfer-Encoding: base64", StringComparison.Ordinal);
        if (start < 0) return eml;
        var lines = eml[start..].Split('\n').Skip(1).Select(l => l.Trim()).SkipWhile(l => l.Length == 0).TakeWhile(l => l.Length > 0 && !l.StartsWith("--"));
        return System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(string.Concat(lines)));
    }

    // ---------------- announcements ----------------

    [Fact]
    public async Task Teachers_send_notices_to_their_sections_and_see_who_read_them()
    {
        var teacher = await api.ClientForAsync(Demo, "teacher@demo-school.in");
        var parent = await api.ClientForAsync(Demo, "parent@demo-school.in");
        var student = await api.ClientForAsync(Demo, "student@demo-school.in");
        var sixA = await SixAAsync();

        var options = await Ok<AudienceOptions>(teacher.GetAsync("/api/v1/announcements/audience-options"));
        Assert.False(options.CanTargetSchool);
        Assert.Contains(options.Sections, s => s.Id == sixA);
        Assert.Empty(options.Roles);

        SaveAnnouncementRequest Req(AudienceType a, IReadOnlyList<Guid>? ids, string[] groups, string[]? channels = null) =>
            new("Bring an old newspaper", "Please send an old newspaper with your child tomorrow for the art class.", a, ids, groups, false, true, false, channels, null);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Fail(teacher.PostAsJsonAsync("/api/v1/announcements", Req(AudienceType.School, null, ["parents"]), J))).Code);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Fail(teacher.PostAsJsonAsync("/api/v1/announcements", Req(AudienceType.Section, [sixA], ["staff"]), J))).Code);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Fail(teacher.PostAsJsonAsync("/api/v1/announcements", Req(AudienceType.Section, [sixA], ["parents"], ["sms"]), J))).Code);

        var draft = await Ok<AnnouncementDetail>(teacher.PostAsJsonAsync("/api/v1/announcements", Req(AudienceType.Section, [sixA], ["parents", "students"]), J));
        Assert.Equal(AnnouncementStatus.Draft, draft.Status);
        Assert.True(draft.EstimatedRecipients >= 2);
        var published = await Ok<AnnouncementDetail>(teacher.PostAsJsonAsync($"/api/v1/announcements/{draft.Id}/publish", new ScheduleRequest(null), J));
        Assert.Equal(AnnouncementStatus.Published, published.Status);
        Assert.Equal(2, published.Recipients);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Fail(teacher.PutAsJsonAsync($"/api/v1/announcements/{draft.Id}", Req(AudienceType.Section, [sixA], ["parents"]), J))).Code);

        // The parent sees it as new, opens and acknowledges it; the inbox notification is marked read with it.
        var mine = await Ok<PagedResult<MyNotice>>(parent.GetAsync("/api/v1/notices"));
        var notice = mine.Items.Single(n => n.Id == draft.Id);
        Assert.Null(notice.ReadAt);
        Assert.Equal("Aarav", notice.ForStudent);
        var inbox = await Ok<PagedResult<InboxItem>>(parent.GetAsync("/api/v1/inbox?unreadOnly=true"));
        Assert.Contains(inbox.Items, i => i.Type == "ANNOUNCEMENT" && i.DataJson!.Contains(draft.Id.ToString()));
        notice = await Ok<MyNotice>(parent.PostAsync($"/api/v1/notices/{draft.Id}/acknowledge", null));
        Assert.NotNull(notice.ReadAt);
        Assert.NotNull(notice.AcknowledgedAt);
        inbox = await Ok<PagedResult<InboxItem>>(parent.GetAsync("/api/v1/inbox?unreadOnly=true"));
        Assert.DoesNotContain(inbox.Items, i => i.Type == "ANNOUNCEMENT" && i.DataJson!.Contains(draft.Id.ToString()));

        var stats = await Ok<AnnouncementStats>(teacher.GetAsync($"/api/v1/announcements/{draft.Id}/stats"));
        Assert.Equal((2, 1, 1), (stats.Recipients, stats.Read, stats.Acknowledged));
        Assert.Contains(stats.Rows, row => row.Role == "student" && row.AcknowledgedAt == null);
        Assert.Contains(stats.Deliveries, d => d.Channel == NotificationChannel.Push);
        var export = await teacher.GetAsync($"/api/v1/announcements/{draft.Id}/stats/export");
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", export.Content.Headers.ContentType?.MediaType);

        // A reminder goes only to the student who hasn't acknowledged, and not twice within 12 hours.
        var reminded = await Ok<Dictionary<string, int>>(teacher.PostAsync($"/api/v1/announcements/{draft.Id}/remind", null));
        Assert.Equal(1, reminded["reminded"]);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Fail(teacher.PostAsync($"/api/v1/announcements/{draft.Id}/remind", null))).Code);
        Assert.Contains((await Ok<PagedResult<InboxItem>>(student.GetAsync("/api/v1/inbox"))).Items, i => i.Type == "ANNOUNCEMENT_REMINDER");

        // Withdrawn: gone from the parent's notices.
        await Ok<AnnouncementDetail>(teacher.PostAsJsonAsync($"/api/v1/announcements/{draft.Id}/withdraw", new WithdrawRequest("Art class moved to next week."), J));
        Assert.DoesNotContain((await Ok<PagedResult<MyNotice>>(parent.GetAsync("/api/v1/notices"))).Items, n => n.Id == draft.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await Fail(parent.PostAsync($"/api/v1/notices/{draft.Id}/open", null))).Code);

        // Students can't write notices.
        Assert.False((await student.PostAsJsonAsync("/api/v1/announcements", Req(AudienceType.Section, [sixA], ["parents"]), J)).IsSuccessStatusCode);
    }

    [Fact]
    public async Task Office_schedules_notices_with_attachments_that_only_recipients_can_open()
    {
        var admin = await api.ClientForAsync(Demo, "admin@demo-school.in");
        var parent = await api.ClientForAsync(Demo, "parent@demo-school.in");

        // The seeded circular's PDF opens for a recipient.
        var list = await Ok<PagedResult<AnnouncementListItem>>(admin.GetAsync("/api/v1/announcements?status=Published"));
        var circular = list.Items.Single(i => i.Title == "Winter break and new school timings");
        Assert.True(circular.Recipients >= 9 && circular.Acknowledged >= 1 && circular.Attachments == 1);
        var detail = await Ok<AnnouncementDetail>(admin.GetAsync($"/api/v1/announcements/{circular.Id}"));
        var pdf = await parent.GetAsync($"/api/v1/files/{detail.Attachments[0].FileId}");
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
        Assert.StartsWith("%PDF", await pdf.Content.ReadAsStringAsync());

        // A draft for staff only with a PDF: the parent can't open the file.
        var staffOnly = await Ok<AnnouncementDetail>(admin.PostAsJsonAsync("/api/v1/announcements",
            new SaveAnnouncementRequest("Staff meeting agenda", "Agenda for Saturday's staff meeting is attached.", AudienceType.School, null, ["staff"], true, false, false, null, null), J));
        using var form = new MultipartFormDataContent();
        var bytes = "%PDF-1.4\n% agenda\n"u8.ToArray();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(file, "file", "agenda.pdf");
        staffOnly = await Ok<AnnouncementDetail>(admin.PostAsync($"/api/v1/announcements/{staffOnly.Id}/attachments", form));
        Assert.Single(staffOnly.Attachments);
        Assert.False((await parent.GetAsync($"/api/v1/files/{staffOnly.Attachments[0].FileId}")).IsSuccessStatusCode);

        // Scheduled for later, then published by the job when due.
        var scheduled = await Ok<AnnouncementDetail>(admin.PostAsJsonAsync($"/api/v1/announcements/{staffOnly.Id}/publish", new ScheduleRequest(DateTime.UtcNow.AddHours(2)), J));
        Assert.Equal(AnnouncementStatus.Scheduled, scheduled.Status);
        Assert.Equal(0, scheduled.Recipients);
        await InSchoolAsync(s => s.Get<AppDbContext>().Announcements.Where(a => a.Id == staffOnly.Id).ExecuteUpdateAsync(u => u.SetProperty(a => a.PublishAt, DateTime.UtcNow.AddMinutes(-1))));
        Assert.True(await InSchoolAsync(s => s.Get<AnnouncementService>().PublishDueAsync(CancellationToken.None)) >= 1);
        var done = await Ok<AnnouncementDetail>(admin.GetAsync($"/api/v1/announcements/{staffOnly.Id}"));
        Assert.Equal(AnnouncementStatus.Published, done.Status);
        Assert.True(done.Recipients >= 7);
        var teacher = await api.ClientForAsync(Demo, "teacher@demo-school.in");
        Assert.Equal(HttpStatusCode.OK, (await teacher.GetAsync($"/api/v1/files/{staffOnly.Attachments[0].FileId}")).StatusCode);
        Assert.DoesNotContain((await Ok<PagedResult<MyNotice>>(parent.GetAsync("/api/v1/notices"))).Items, n => n.Id == staffOnly.Id);

        // Scheduling too far ahead is refused; the seeded schedule and draft are listed.
        var later = await Ok<AnnouncementDetail>(admin.PostAsJsonAsync("/api/v1/announcements",
            new SaveAnnouncementRequest("Far away", "Text", AudienceType.School, null, ["parents"], false, false, false, null, null), J));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Fail(admin.PostAsJsonAsync($"/api/v1/announcements/{later.Id}/publish", new ScheduleRequest(DateTime.UtcNow.AddDays(90)), J))).Code);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/v1/announcements/{later.Id}")).StatusCode);
        Assert.Contains((await Ok<PagedResult<AnnouncementListItem>>(admin.GetAsync("/api/v1/announcements?status=Scheduled"))).Items, i => i.Title.StartsWith("Parent-teacher meeting"));
        Assert.Contains((await Ok<PagedResult<AnnouncementListItem>>(admin.GetAsync("/api/v1/announcements?status=Draft"))).Items, i => i.Title.StartsWith("Fee concession"));
    }

    // ---------------- messages ----------------

    [Fact]
    public async Task Parents_and_teachers_talk_in_threads_with_unread_counts_and_files()
    {
        var parent = await api.ClientForAsync(Demo, "parent@demo-school.in");
        var teacher = await api.ClientForAsync(Demo, "teacher@demo-school.in");
        var student = await api.ClientForAsync(Demo, "student@demo-school.in");
        Guid teacherUser = await UserAsync("teacher@demo-school.in"), accountsUser = await UserAsync("accounts@demo-school.in");

        var contacts = await Ok<List<ContactView>>(parent.GetAsync("/api/v1/messages/contacts"));
        Assert.Contains(contacts, c => c.UserId == teacherUser && c.IsStaff);
        Assert.Contains(contacts, c => c.Role.Contains("Principal") && c.IsStaff);
        Assert.DoesNotContain(contacts, c => c.UserId == accountsUser);
        var aarav = contacts.First(c => c.UserId == teacherUser).StudentId!.Value;

        // The seeded conversations are there; the teacher's reply about fractions is unread for the parent.
        var threads = await Ok<PagedResult<ThreadListItem>>(parent.GetAsync("/api/v1/messages/threads"));
        Assert.Contains(threads.Items, t => t.Subject == "School bus late in the mornings" && t.IsResolved);
        Assert.Equal(1, threads.Items.Single(t => t.Subject == "Help with fractions homework").Unread);

        Assert.False((await parent.PostAsJsonAsync("/api/v1/messages/threads", new StartThreadRequest(accountsUser, aarav, "Fee query", "General", "Hello"), J)).IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Fail(student.PostAsJsonAsync("/api/v1/messages/threads", new StartThreadRequest(teacherUser, aarav, "Hi", "General", "Hello"), J))).Code);

        var thread = await Ok<ThreadView>(parent.PostAsJsonAsync("/api/v1/messages/threads",
            new StartThreadRequest(teacherUser, aarav, "Leave on Monday", "Request", "Aarav will be absent on Monday for a family function."), J));
        Assert.False(thread.CanResolve);
        var summary = await Ok<InboxSummary>(teacher.GetAsync("/api/v1/inbox/summary"));
        Assert.True(summary.Messages >= 1);
        var teacherList = await Ok<PagedResult<ThreadListItem>>(teacher.GetAsync("/api/v1/messages/threads?unreadOnly=true"));
        Assert.Equal(1, teacherList.Items.Single(t => t.Id == thread.Id).Unread);

        var opened = await Ok<ThreadView>(teacher.GetAsync($"/api/v1/messages/threads/{thread.Id}"));
        Assert.True(opened.CanResolve);
        Assert.DoesNotContain((await Ok<PagedResult<ThreadListItem>>(teacher.GetAsync("/api/v1/messages/threads?unreadOnly=true"))).Items, t => t.Id == thread.Id);

        // Reply with a photo; the parent can open it, the student (not in the conversation) can't.
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent("Noted. Here is the homework he will miss."), "body");
        var png = new ByteArrayContent(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=="));
        png.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(png, "file", "homework.png");
        var withFile = await Ok<ThreadView>(teacher.PostAsync($"/api/v1/messages/threads/{thread.Id}/messages/file", form));
        var attachment = withFile.Messages[^1].Attachment!;
        Assert.Equal("homework.png", attachment.FileName);
        var parentView = await Ok<PagedResult<ThreadListItem>>(parent.GetAsync("/api/v1/messages/threads"));
        Assert.Equal(1, parentView.Items.Single(t => t.Id == thread.Id).Unread);
        Assert.Equal(HttpStatusCode.OK, (await parent.GetAsync($"/api/v1/files/{attachment.FileId}")).StatusCode);
        Assert.False((await student.GetAsync($"/api/v1/files/{attachment.FileId}")).IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Fail(student.GetAsync($"/api/v1/messages/threads/{thread.Id}"))).Code);

        // Only staff mark a conversation resolved.
        Assert.False((await parent.PostAsync($"/api/v1/messages/threads/{thread.Id}/resolve", null)).IsSuccessStatusCode);
        var resolved = await Ok<ThreadView>(teacher.PostAsync($"/api/v1/messages/threads/{thread.Id}/resolve", null));
        Assert.True(resolved.IsResolved);
        Assert.NotNull(resolved.ResolvedBy);
    }

    // ---------------- meetings ----------------

    [Fact]
    public async Task Meetings_go_from_request_to_confirmed_to_notes()
    {
        var parent = await api.ClientForAsync(Demo, "parent@demo-school.in");
        var teacher = await api.ClientForAsync(Demo, "teacher@demo-school.in");

        var mine = await Ok<List<MeetingView>>(teacher.GetAsync("/api/v1/meetings?upcoming=true"));
        var requested = mine.Single(m => m.Status == "Requested");
        Assert.True(requested.AwaitingMe);
        Assert.Contains(await Ok<List<MeetingView>>(parent.GetAsync("/api/v1/meetings?upcoming=false")), m => m.Status == "Done" && m.Notes != null);

        // The teacher proposes another time; now it waits for the parent, who confirms.
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Fail(parent.PostAsJsonAsync($"/api/v1/meetings/{requested.Id}/respond", new RespondMeetingRequest("confirm", null, null), J))).Code);
        var newTime = requested.ScheduledAt.AddHours(1);
        var proposed = await Ok<MeetingView>(teacher.PostAsJsonAsync($"/api/v1/meetings/{requested.Id}/respond", new RespondMeetingRequest("propose", newTime, "I have a class at 2."), J));
        Assert.False(proposed.AwaitingMe);
        Assert.Equal(newTime, proposed.ScheduledAt);
        var confirmed = await Ok<MeetingView>(parent.PostAsJsonAsync($"/api/v1/meetings/{requested.Id}/respond", new RespondMeetingRequest("confirm", null, "See you then."), J));
        Assert.Equal("Confirmed", confirmed.Status);
        Assert.Contains((await Ok<PagedResult<InboxItem>>(teacher.GetAsync("/api/v1/inbox"))).Items, i => i.Type == "MEETING_CONFIRMED");

        // Another request overlapping the confirmed meeting is refused.
        var clash = new RequestMeetingRequest(confirmed.StudentId, confirmed.TeacherId, null, newTime.AddMinutes(5), 15, "Phone", "Quick question");
        var (code, body) = await Fail(parent.PostAsJsonAsync("/api/v1/meetings", clash, J));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, code);
        Assert.Contains("already has a meeting", body, StringComparison.OrdinalIgnoreCase);

        // Notes only once it has happened, and only by the teacher.
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Fail(teacher.PostAsJsonAsync($"/api/v1/meetings/{requested.Id}/complete", new CompleteMeetingRequest("Notes"), J))).Code);
        await InSchoolAsync(s => s.Get<AppDbContext>().ParentTeacherMeetings.Where(m => m.Id == requested.Id).ExecuteUpdateAsync(u => u.SetProperty(m => m.ScheduledAt, DateTime.UtcNow.AddMinutes(-30))));
        Assert.False((await parent.PostAsJsonAsync($"/api/v1/meetings/{requested.Id}/complete", new CompleteMeetingRequest("Notes"), J)).IsSuccessStatusCode);
        var done = await Ok<MeetingView>(teacher.PostAsJsonAsync($"/api/v1/meetings/{requested.Id}/complete", new CompleteMeetingRequest("Aarav is improving in fractions. Practise ten sums daily."), J));
        Assert.Equal("Done", done.Status);
        Assert.Contains((await Ok<PagedResult<InboxItem>>(parent.GetAsync("/api/v1/inbox"))).Items, i => i.Type == "MEETING_NOTES");

        // A new request from the parent, then cancelled with a reason.
        var when = DateTime.UtcNow.Date.AddDays(5).AddHours(9);
        var request = await Ok<MeetingView>(parent.PostAsJsonAsync("/api/v1/meetings", new RequestMeetingRequest(confirmed.StudentId, confirmed.TeacherId, null, when, 15, "Video", "Exam preparation"), J));
        Assert.Equal("Requested", request.Status);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Fail(parent.PostAsJsonAsync($"/api/v1/meetings/{request.Id}/respond", new RespondMeetingRequest("cancel", null, null), J))).Code);
        Assert.Equal("Cancelled", (await Ok<MeetingView>(parent.PostAsJsonAsync($"/api/v1/meetings/{request.Id}/respond", new RespondMeetingRequest("cancel", null, "Sorted it out on the phone."), J))).Status);
    }

    // ---------------- office ----------------

    [Fact]
    public async Task Office_sees_deliveries_and_parent_history_and_retries_failures()
    {
        var admin = await api.ClientForAsync(Demo, "admin@demo-school.in");
        var teacher = await api.ClientForAsync(Demo, "teacher@demo-school.in");

        var summary = await Ok<DeliverySummary>(admin.GetAsync("/api/v1/notifications/deliveries/summary"));
        Assert.True(summary.PushConfigured);
        Assert.Equal(500, summary.SmsLimit);
        Assert.Equal(3, summary.Channels.Count);
        var skipped = await Ok<PagedResult<DeliveryRow>>(admin.GetAsync("/api/v1/notifications/deliveries?channel=Push&status=Skipped"));
        Assert.Contains(skipped.Items, d => d.Error == "No phone with the app signed in.");
        var sms = await Ok<PagedResult<DeliveryRow>>(admin.GetAsync("/api/v1/notifications/deliveries?channel=Sms&search=Winter"));
        Assert.NotEmpty(sms.Items);
        Assert.All(sms.Items, d => Assert.Equal(NotificationChannel.Sms, d.Channel));

        // A failed SMS can be sent again.
        var failedId = sms.Items[0].Id;
        await InSchoolAsync(s => s.Get<AppDbContext>().NotificationLogs.Where(l => l.Id == failedId)
            .ExecuteUpdateAsync(u => u.SetProperty(l => l.Status, DeliveryStatus.Failed).SetProperty(l => l.Error, "Invalid mobile number")));
        var requeued = await Ok<Dictionary<string, int>>(admin.PostAsJsonAsync("/api/v1/notifications/deliveries/retry", new { ids = new[] { failedId } }, J));
        Assert.Equal(1, requeued["requeued"]);
        await DispatchAsync();
        Assert.Equal(DeliveryStatus.Sent, (await InSchoolAsync(s => s.Get<AppDbContext>().NotificationLogs.Where(l => l.Id == failedId).Select(l => l.Status).FirstAsync())));

        // The parent's history: notices with how each went, conversations and meetings.
        var parentId = await InSchoolAsync(s => { var db0 = s.Get<AppDbContext>(); return db0.Parents.Where(p => db0.Users.Any(u => u.Id == p.UserId && u.Email == "parent@demo-school.in")).Select(p => p.Id).FirstAsync(); });
        var history = await Ok<CommunicationHistory>(admin.GetAsync($"/api/v1/notifications/parents/{parentId}/history"));
        Assert.True(history.HasLogin);
        Assert.True(history.AnnouncementsReceived >= 3);
        Assert.Contains(history.Threads, t => t.Subject == "School bus late in the mornings");
        Assert.True(history.Meetings.Count >= 2);
        Assert.Contains(history.Notices, n => n.Type == "ANNOUNCEMENT" && n.Deliveries.Any(d => d.Channel == NotificationChannel.Sms));

        // Notification settings are validated.
        var settings = await Ok<NotificationSettings>(admin.GetAsync("/api/v1/notifications/settings"));
        Assert.True(settings.Rules["attendance"].Sms);
        Assert.Equal(HttpStatusCode.BadRequest, (await Fail(admin.PutAsJsonAsync("/api/v1/notifications/settings", settings with { SmsDailyLimit = -5 }, J))).Code);
        Assert.Equal(HttpStatusCode.BadRequest, (await Fail(admin.PutAsJsonAsync("/api/v1/notifications/settings", settings with { QuietFrom = "25:00" }, J))).Code);

        Assert.Equal(HttpStatusCode.Forbidden, (await Fail(teacher.GetAsync("/api/v1/notifications/deliveries"))).Code);
        Assert.Equal(HttpStatusCode.Forbidden, (await Fail(teacher.GetAsync($"/api/v1/notifications/parents/{parentId}/history"))).Code);
        Assert.Equal(HttpStatusCode.Forbidden, (await Fail(teacher.GetAsync("/api/v1/notifications/settings"))).Code);
    }

    [Fact]
    public async Task Inbox_counts_and_marks_everything_read()
    {
        var parent = await api.ClientForAsync(Demo, "parent@demo-school.in");
        var summary = await Ok<InboxSummary>(parent.GetAsync("/api/v1/inbox/summary"));
        Assert.True(summary.Notices >= 1);
        var page = await Ok<PagedResult<InboxItem>>(parent.GetAsync("/api/v1/inbox"));
        Assert.Contains(page.Items, i => i.Category == "announcements");
        Assert.Contains(page.Items, i => i.Category == "messages");
        var first = page.Items.First(i => i.ReadAt == null);
        Assert.Equal(HttpStatusCode.NoContent, (await parent.PostAsync($"/api/v1/inbox/{first.Id}/read", null)).StatusCode);
        var marked = await Ok<Dictionary<string, int>>(parent.PostAsync("/api/v1/inbox/read-all", null));
        Assert.True(marked["marked"] >= 0);
        Assert.Equal(0, (await Ok<InboxSummary>(parent.GetAsync("/api/v1/inbox/summary"))).Notifications);
    }
}

