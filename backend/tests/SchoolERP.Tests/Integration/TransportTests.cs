using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SchoolERP.Application.Common;
using SchoolERP.Application.Fees;
using SchoolERP.Application.People;
using SchoolERP.Application.Transport;
using SchoolERP.Domain.Enums;
using SchoolERP.Infrastructure.Persistence;

namespace SchoolERP.Tests.Integration;

/// <summary>
/// Phase 13 transport against the demo school: three routes around Zirakpur with stop fees (June not charged), four vehicles
/// (insurance due soon, PUC lapsed), three drivers, ~40 riders (Aarav and Diya at Green Enclave on Route 3), demo GPS trackers
/// DEMO-GPS-0001/0002 with keys "demo-key-{device}".
/// </summary>
public class TransportTests(ApiFactory api) : IClassFixture<ApiFactory>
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

    private async Task<T> InSchoolAsync<T>(Func<ScopeExtensions.SchoolScope, Task<T>> work)
    {
        Guid school;
        using (var scope = api.Services.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<ExecutionContextOverride>().RunAsSystem();
            school = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Schools.IgnoreQueryFilters().Where(s => s.Code == Demo).Select(s => s.Id).FirstAsync();
        }
        using var s = api.Services.CreateScopeForSchool(school);
        return await work(s);
    }

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow + TimeSpan.FromHours(5.5));

    /// <summary>Students on a fee structure with no transport at all (from the end of the class lists).</summary>
    private Task<List<Guid>> WalkersAsync(int count) => InSchoolAsync(s =>
    {
        var db = s.Get<AppDbContext>();
        return db.StudentEnrollments.Where(e => e.IsCurrent && e.Student.Status == StudentStatus.Active && !db.StudentTransportMappings.Any(m => m.StudentId == e.StudentId)
                && db.StudentFeeAssignments.Any(a => a.StudentId == e.StudentId && a.IsActive))
            .OrderByDescending(e => e.Section.Class.DisplayOrder).ThenByDescending(e => e.RollNumber).Select(e => e.StudentId).Take(count).ToListAsync();
    });

    private static decimal TransportDues(StudentFeeAccount a) => a.Demands.Where(d => d.HeadName == "Transport fee" && d.Status != DemandStatus.Cancelled).Sum(d => d.Gross);

    // ---------------- fleet ----------------

    [Fact]
    public async Task Fleet_tracks_documents_and_gps_keys_are_write_only()
    {
        var tm = await api.ClientForAsync(Demo, "transport@demo-school.in");
        var vehicles = await Ok<List<VehicleView>>(tm.GetAsync("/api/v1/transport/vehicles"));
        Assert.Equal(4, vehicles.Count);
        Assert.Contains(vehicles.Single(v => v.RegistrationNumber == "PB 70 C 9081").Documents, d => d.Document.StartsWith("Pollution") && d.Level == "expired");
        Assert.Contains(vehicles.Single(v => v.RegistrationNumber == "PB 65 AC 4521").Documents, d => d.Document == "Insurance" && d.Level == "soon");
        var alerts = await Ok<List<AlertRow>>(tm.GetAsync("/api/v1/transport/alerts"));
        Assert.Contains(alerts, a => a.Kind == "driver" && a.Document == "Driving licence" && a.Level == "soon");
        Assert.Contains(alerts, a => a.Kind == "driver" && a.Document == "Police verification");

        Assert.Equal(HttpStatusCode.BadRequest, (await Fail(tm.PostAsJsonAsync("/api/v1/transport/vehicles", new SaveVehicleRequest("HELLO", "Bus", null, 30, null, null, null, null, null, true), J))).Code);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Fail(tm.PostAsJsonAsync("/api/v1/transport/vehicles", new SaveVehicleRequest("pb65ab1234", "Bus", null, 30, null, null, null, null, null, true), J))).Code);
        var van = await Ok<VehicleView>(tm.PostAsJsonAsync("/api/v1/transport/vehicles", new SaveVehicleRequest("pb-65-zz-0001", "Van", "Test", 8, Today.AddYears(1), Today.AddYears(1), Today.AddYears(1), Today.AddYears(1), "TEST-GPS-1", true), J));
        Assert.Equal("PB 65 ZZ 0001", van.RegistrationNumber);
        Assert.False(van.HasGpsKey);
        var key = await Ok<GpsKeyResult>(tm.PostAsync($"/api/v1/transport/vehicles/{van.Id}/gps-key", null));
        Assert.Equal(48, key.Key.Length);
        var raw = await (await tm.GetAsync("/api/v1/transport/vehicles")).Content.ReadAsStringAsync();
        Assert.DoesNotContain(key.Key, raw);

        Assert.Equal(HttpStatusCode.BadRequest, (await Fail(tm.PostAsJsonAsync("/api/v1/transport/drivers", new SaveDriverRequest("X", "12345", "L1", Today, null, null, false, true), J))).Code);
        var driver = await Ok<DriverView>(tm.PostAsJsonAsync("/api/v1/transport/drivers", new SaveDriverRequest("Test Driver", "9876509999", "pb65 2020 0099", Today.AddDays(10), "Asha", "9876508888", true, true), J));
        Assert.Equal("soon", driver.License.Level);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Fail(tm.PostAsJsonAsync("/api/v1/transport/drivers", new SaveDriverRequest("Dup", "9876509998", "PB65 2020 0099", Today.AddDays(10), null, null, true, true), J))).Code);

        // A vehicle running a route can't be deleted or switched off.
        var routeBus = vehicles.Single(v => v.RegistrationNumber == "PB 65 AB 1234");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Fail(tm.DeleteAsync($"/api/v1/transport/vehicles/{routeBus.Id}"))).Code);
        Assert.Equal(HttpStatusCode.NoContent, (await tm.DeleteAsync($"/api/v1/transport/vehicles/{van.Id}")).StatusCode);

        var teacher = await api.ClientForAsync(Demo, "teacher@demo-school.in");
        Assert.All(await Ok<List<VehicleView>>(teacher.GetAsync("/api/v1/transport/vehicles")), v => Assert.Null(v.GpsDeviceId));
        Assert.Equal(HttpStatusCode.Forbidden, (await Fail(teacher.PostAsJsonAsync("/api/v1/transport/drivers", new SaveDriverRequest("X", "9876509997", "L2", Today, null, null, false, true), J))).Code);
    }

    [Fact]
    public async Task Gps_points_need_the_device_key_and_drive_live_positions_and_approach_alerts()
    {
        var anon = api.CreateClient();
        HttpRequestMessage Post(string device, string key, object body)
        {
            var m = new HttpRequestMessage(HttpMethod.Post, "/api/v1/transport/gps") { Content = JsonContent.Create(body, options: J) };
            m.Headers.Add("X-Device-Id", device);
            m.Headers.Add("X-Device-Key", key);
            return m;
        }
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.SendAsync(Post("DEMO-GPS-0001", "wrong", new[] { new GpsPing(30.65m, 76.82m, 20, null, null) }))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.SendAsync(Post("NO-SUCH", "x", new[] { new GpsPing(30.65m, 76.82m, 20, null, null) }))).StatusCode);

        // Route 1's bus nears Dhakoli Main Market. A rider there for the current run (pickup before noon, drop after) is alerted once.
        var stop = await InSchoolAsync(s => s.Get<AppDbContext>().TransportStops.Where(x => x.Name == "Dhakoli Main Market").Select(x => new { x.Id, x.Latitude, x.Longitude }).FirstAsync());
        var res = await anon.SendAsync(Post("DEMO-GPS-0001", "demo-key-DEMO-GPS-0001", new[]
        {
            new GpsPing(stop.Latitude!.Value + 0.01m, stop.Longitude!.Value, 25, 180, DateTime.UtcNow.AddSeconds(-20)),
            new GpsPing(stop.Latitude.Value + 0.002m, stop.Longitude.Value, 22, 180, DateTime.UtcNow),
            new GpsPing(999, 999, 10, null, null),
        }));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal(2, (await res.Content.ReadFromJsonAsync<Dictionary<string, int>>(J))!["stored"]);

        var tm = await api.ClientForAsync(Demo, "transport@demo-school.in");
        var routes = await Ok<List<RouteListItem>>(tm.GetAsync("/api/v1/transport/routes"));
        var r1 = routes.Single(r => r.Code == "R1");
        var live = await Ok<LiveBus>(tm.GetAsync($"/api/v1/transport/routes/{r1.Id}/live"));
        Assert.False(live.Stale);
        Assert.Equal("Dhakoli Main Market", live.NearestStop);
        Assert.True(live.Trail.Count >= 2);

        // Approach alerts reach families with the app: Route 3's bus gets a tracker and nears Aarav's stop (he rides both ways).
        var buses = await Ok<List<VehicleView>>(tm.GetAsync("/api/v1/transport/vehicles"));
        var r3bus = buses.Single(v => v.RegistrationNumber == "PB 70 C 9081");
        await Ok<VehicleView>(tm.PutAsJsonAsync($"/api/v1/transport/vehicles/{r3bus.Id}", new SaveVehicleRequest(r3bus.RegistrationNumber, r3bus.VehicleType, r3bus.Model, r3bus.Capacity,
            r3bus.FitnessValidTill, r3bus.InsuranceValidTill, r3bus.PucValidTill, r3bus.PermitValidTill, "TEST-R3", true), J));
        var key = await Ok<GpsKeyResult>(tm.PostAsync($"/api/v1/transport/vehicles/{r3bus.Id}/gps-key", null));
        var green = await InSchoolAsync(s => s.Get<AppDbContext>().TransportStops.Where(x => x.Name == "Green Enclave").Select(x => new { x.Latitude, x.Longitude }).FirstAsync());
        Assert.Equal(HttpStatusCode.OK, (await anon.SendAsync(Post("TEST-R3", key.Key, new[] { new GpsPing(green.Latitude!.Value + 0.003m, green.Longitude!.Value, 24, 0, null) }))).StatusCode);
        var aarav = await InSchoolAsync(s => s.Get<AppDbContext>().Students.Where(x => x.FirstName == "Aarav" && x.LastName == "Parent").Select(x => x.Id).FirstAsync());
        var parent = await api.ClientForAsync(Demo, "parent@demo-school.in");
        var inbox = await Ok<InboxPage>(parent.GetAsync("/api/v1/inbox?pageSize=50"));
        var alert = inbox.Items.Single(i => i.Type == "BUS_APPROACHING" && i.DataJson!.Contains(aarav.ToString()));
        Assert.Contains("Green Enclave", alert.Body);
        await anon.SendAsync(Post("TEST-R3", key.Key, new[] { new GpsPing(green.Latitude.Value + 0.001m, green.Longitude.Value, 18, 0, null) }));
        inbox = await Ok<InboxPage>(parent.GetAsync("/api/v1/inbox?pageSize=50"));
        Assert.Single(inbox.Items, i => i.Type == "BUS_APPROACHING" && i.DataJson!.Contains(aarav.ToString()));   // once per run
        var card = await Ok<MyTransport>(parent.GetAsync($"/api/v1/transport/me?studentId={aarav}"));
        Assert.NotNull(card.Live);
        Assert.InRange(card.DistanceToStopMeters!.Value, 50, 300);
        Assert.NotNull(card.EtaMinutes);

        // The development simulator drives Route 2's bus from its first stop.
        var r2 = routes.Single(r => r.Code == "R2");
        var sim = await Ok<Dictionary<string, int>>(tm.PostAsync($"/api/v1/transport/routes/{r2.Id}/simulate", null));
        Assert.True(sim["points"] > 10);
        await Task.Delay(TimeSpan.FromSeconds(sim["tickSeconds"] + 2));
        Assert.NotNull((await Ok<RouteDetail>(tm.GetAsync($"/api/v1/transport/routes/{r2.Id}"))).Live);
    }

    // ---------------- routes, riders, fees ----------------

    [Fact]
    public async Task Riders_pay_by_stop_and_month_and_vehicles_are_never_overfilled()
    {
        var tm = await api.ClientForAsync(Demo, "transport@demo-school.in");
        var acc = await api.ClientForAsync(Demo, "accounts@demo-school.in");
        var walkers = await WalkersAsync(3);

        // A small van on a new route with two stops (fees 900 and 1300).
        var van = await Ok<VehicleView>(tm.PostAsJsonAsync("/api/v1/transport/vehicles", new SaveVehicleRequest("CH 01 XY 0002", "Van", null, 1, Today.AddYears(1), Today.AddYears(1), Today.AddYears(1), Today.AddYears(1), null, true), J));
        var route = await Ok<RouteDetail>(tm.PostAsJsonAsync("/api/v1/transport/routes", new SaveRouteRequest("Test Route", "TR", van.Id, null, true), J));
        route = await Ok<RouteDetail>(tm.PostAsJsonAsync($"/api/v1/transport/routes/{route.Id}/stops", new SaveStopRequest("Far Stop", null, null, new TimeOnly(7, 0), new TimeOnly(15, 0), 30.66m, 76.84m, 1300), J));
        route = await Ok<RouteDetail>(tm.PostAsJsonAsync($"/api/v1/transport/routes/{route.Id}/stops", new SaveStopRequest("Near Stop", null, 1, new TimeOnly(7, 15), new TimeOnly(14, 45), 30.65m, 76.83m, 900), J));
        Assert.Equal(["Near Stop", "Far Stop"], route.Stops.Select(s => s.Name));      // inserted at position 1
        route = await Ok<RouteDetail>(tm.PutAsJsonAsync($"/api/v1/transport/routes/{route.Id}/stops/order", new ReorderStopsRequest(route.Stops.Select(s => s.Id).Reverse().ToList()), J));
        var far = route.Stops[0]; var near = route.Stops[1];
        Assert.Equal("Far Stop", far.Name);
        Assert.Equal(HttpStatusCode.BadRequest, (await Fail(tm.PostAsJsonAsync($"/api/v1/transport/routes/{route.Id}/stops", new SaveStopRequest("Half", null, null, new TimeOnly(7, 0), new TimeOnly(15, 0), 30.6m, null, 100), J))).Code);

        // From the 1st of next month: dues follow the stop fee for the months left (June not charged).
        var session = await InSchoolAsync(s => s.Get<AppDbContext>().AcademicSessions.FirstAsync(x => x.IsCurrent));
        var from = new DateOnly(Today.Year, Today.Month, 1).AddMonths(1);
        var before = await Ok<StudentFeeAccount>(acc.GetAsync($"/api/v1/fees/students/{walkers[0]}"));
        Assert.Equal(0, TransportDues(before));
        var row = await Ok<RiderRow>(tm.PostAsJsonAsync("/api/v1/transport/riders", new AssignTransportRequest(walkers[0], far.Id, TransportDirection.Both, from, null), J));
        Assert.Equal((far.Id, (DateOnly?)null), (row.StopId, row.ToDate));
        var expected = TransportMath.ChargedMonths(session.StartDate, session.EndDate, [new TransportMath.Use(from, null, 1300)], [6]).Sum(m => m.Fee);
        var after = await Ok<StudentFeeAccount>(acc.GetAsync($"/api/v1/fees/students/{walkers[0]}"));
        Assert.Equal(expected, TransportDues(after));
        Assert.True(after.OptionalHeads.Single(h => h.HeadName == "Transport fee").OptedIn);

        // The van seats one: a second rider at the same time is refused, a drop-only rider... also needs a seat on the drop run.
        var (code, body) = await Fail(tm.PostAsJsonAsync("/api/v1/transport/riders", new AssignTransportRequest(walkers[1], near.Id, TransportDirection.Pickup, from, null), J));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, code);
        Assert.Contains("full", body);
        var bus = (await Ok<List<VehicleView>>(tm.GetAsync("/api/v1/transport/vehicles"))).Single(v => v.RegistrationNumber == "PB 65 AB 1234");
        (code, body) = await Fail(tm.PutAsJsonAsync($"/api/v1/transport/vehicles/{bus.Id}", new SaveVehicleRequest(bus.RegistrationNumber, bus.VehicleType, bus.Model, 5,
            bus.FitnessValidTill, bus.InsuranceValidTill, bus.PucValidTill, bus.PermitValidTill, bus.GpsDeviceId, true), J));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, code);
        Assert.Contains("ride this vehicle", body);

        // Moving to the nearer stop from the month after closes the old assignment the day before; the fee changes from then.
        var move = from.AddMonths(1);
        await Ok<RiderRow>(tm.PostAsJsonAsync("/api/v1/transport/riders", new AssignTransportRequest(walkers[0], near.Id, TransportDirection.Both, move, "Moved house"), J));
        var history = (await Ok<List<RiderRow>>(tm.GetAsync($"/api/v1/transport/riders?includeEnded=true&routeId={route.Id}"))).Where(r => r.StudentId == walkers[0]).OrderBy(r => r.FromDate).ToList();
        Assert.Equal([move.AddDays(-1), (DateOnly?)null], history.Select(h => h.ToDate));
        expected = TransportMath.ChargedMonths(session.StartDate, session.EndDate, [new TransportMath.Use(from, move.AddDays(-1), 1300), new TransportMath.Use(move, null, 900)], [6]).Sum(m => m.Fee);
        Assert.Equal(expected, TransportDues(await Ok<StudentFeeAccount>(acc.GetAsync($"/api/v1/fees/students/{walkers[0]}"))));

        // A stop fee change re-prices riders; a stop in use can't be deleted.
        route = await Ok<RouteDetail>(tm.PutAsJsonAsync($"/api/v1/transport/routes/{route.Id}/stops/{near.Id}", new SaveStopRequest("Near Stop", null, 2, near.PickupTime, near.DropTime, near.Latitude, near.Longitude, 1000), J));
        expected = TransportMath.ChargedMonths(session.StartDate, session.EndDate, [new TransportMath.Use(from, move.AddDays(-1), 1300), new TransportMath.Use(move, null, 1000)], [6]).Sum(m => m.Fee);
        Assert.Equal(expected, TransportDues(await Ok<StudentFeeAccount>(acc.GetAsync($"/api/v1/fees/students/{walkers[0]}"))));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Fail(tm.DeleteAsync($"/api/v1/transport/routes/{route.Id}/stops/{near.Id}"))).Code);

        // Ending before it starts removes the assignments and the transport head (nothing was paid).
        var current = (await Ok<List<RiderRow>>(tm.GetAsync($"/api/v1/transport/riders?routeId={route.Id}"))).Where(r => r.StudentId == walkers[0]).ToList();
        foreach (var c in current.OrderByDescending(c => c.FromDate)) await tm.PostAsJsonAsync($"/api/v1/transport/riders/{c.MappingId}/end", new EndTransportRequest(from.AddDays(-1), null), J);
        var end = await Ok<StudentFeeAccount>(acc.GetAsync($"/api/v1/fees/students/{walkers[0]}"));
        Assert.Equal(0, TransportDues(end));
        Assert.False(end.OptionalHeads.Single(h => h.HeadName == "Transport fee").OptedIn);
        Assert.Equal(before.Summary.Outstanding, end.Summary.Outstanding);

        // Validation: a date outside the session, an inactive route, a student who already uses the stop.
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Fail(tm.PostAsJsonAsync("/api/v1/transport/riders", new AssignTransportRequest(walkers[2], near.Id, TransportDirection.Both, session.EndDate.AddDays(5), null), J))).Code);
        await Ok<RiderRow>(tm.PostAsJsonAsync("/api/v1/transport/riders", new AssignTransportRequest(walkers[2], far.Id, TransportDirection.Drop, from, null), J));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Fail(tm.PostAsJsonAsync("/api/v1/transport/riders", new AssignTransportRequest(walkers[2], far.Id, TransportDirection.Drop, from.AddDays(3), null), J))).Code);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Fail(tm.PutAsJsonAsync($"/api/v1/transport/routes/{route.Id}", new SaveRouteRequest("Test Route", "TR", van.Id, null, false), J))).Code);
    }

    [Fact]
    public async Task Parents_see_their_childs_bus_and_the_office_gets_sheets_and_reports()
    {
        var parent = await api.ClientForAsync(Demo, "parent@demo-school.in");
        var aarav = await InSchoolAsync(s => s.Get<AppDbContext>().Students.Where(x => x.FirstName == "Aarav" && x.LastName == "Parent").Select(x => x.Id).FirstAsync());
        var card = await Ok<MyTransport>(parent.GetAsync($"/api/v1/transport/me?studentId={aarav}"));
        Assert.True(card.Uses);
        Assert.Equal(("Green Enclave", TransportDirection.Both, 1200m), (card.Stop, card.Direction, card.MonthlyFee));
        Assert.StartsWith("Route 3", card.Route);
        Assert.Equal("9876501103", card.DriverMobile);
        Assert.Equal(4, card.Stops.Count);
        var student = await api.ClientForAsync(Demo, "student@demo-school.in");
        Assert.Equal(card.Stop, (await Ok<MyTransport>(student.GetAsync("/api/v1/transport/me"))).Stop);
        var other = (await WalkersAsync(1))[0];
        Assert.Equal(HttpStatusCode.Forbidden, (await Fail(parent.GetAsync($"/api/v1/transport/me?studentId={other}"))).Code);
        Assert.Equal(HttpStatusCode.Forbidden, (await Fail(parent.GetAsync("/api/v1/transport/riders"))).Code);

        // Aarav's transport dues come from his stop: ₹1,200 × 11 months.
        var acc = await api.ClientForAsync(Demo, "accounts@demo-school.in");
        Assert.Equal(13200m, TransportDues(await Ok<StudentFeeAccount>(acc.GetAsync($"/api/v1/fees/students/{aarav}"))));

        var tm = await api.ClientForAsync(Demo, "transport@demo-school.in");
        var overview = await Ok<TransportOverview>(tm.GetAsync("/api/v1/transport/overview"));
        Assert.Equal(3, overview.Routes);
        Assert.True(overview.Riders >= 38 && overview.Alerts.Count >= 3);
        Assert.Equal("stop", overview.FeeMode);
        Assert.Equal(0, overview.StopWithoutTransportHead);
        var r3 = overview.RouteLoads.Single(r => r.Code == "R3");
        var detail = await Ok<RouteDetail>(tm.GetAsync($"/api/v1/transport/routes/{r3.Id}"));
        Assert.Contains(detail.Riders, r => r.StudentId == aarav && r.ParentMobile != null);
        Assert.True(detail.PickupLoad <= detail.Capacity && detail.DropLoad <= detail.Capacity);
        var pdf = await tm.GetAsync($"/api/v1/transport/routes/{r3.Id}/sheet");
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType?.MediaType);
        Assert.StartsWith("%PDF", await pdf.Content.ReadAsStringAsync());
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", (await tm.GetAsync("/api/v1/transport/riders/export")).Content.Headers.ContentType?.MediaType);
        var candidates = await Ok<List<TransportCandidate>>(tm.GetAsync("/api/v1/transport/candidates?search=Aarav"));
        Assert.Contains(candidates, c => c.StudentId == aarav && c.HasTransportHead && c.Current != null);

        // Settings are validated; documents expiring today notify transport managers once.
        var settings = await Ok<TransportSettings>(tm.GetAsync("/api/v1/transport/settings"));
        Assert.Equal(HttpStatusCode.BadRequest, (await Fail(tm.PutAsJsonAsync("/api/v1/transport/settings", settings with { FeeMode = "flat" }, J))).Code);
        await InSchoolAsync(s => s.Get<AppDbContext>().Drivers.Where(d => d.FullName == "Ramesh Kumar").ExecuteUpdateAsync(u => u.SetProperty(d => d.LicenseValidTill, Today.AddDays(7))));
        Task<int> Notices() => InSchoolAsync(s => s.Get<AppDbContext>().Notifications.Where(n => n.Type == "TRANSPORT_DOCUMENT" && n.Body.Contains("Ramesh Kumar")).CountAsync());
        await InSchoolAsync(s => s.Get<TransportLiveService>().DailyAsync(CancellationToken.None));
        var once = await Notices();
        Assert.True(once >= 1);   // one per user who manages transport
        Assert.Contains(await InSchoolAsync(s => s.Get<AppDbContext>().Notifications.Where(n => n.Type == "TRANSPORT_DOCUMENT").Select(n => n.UserId).ToListAsync()),
            u => u == InSchoolAsync(s => s.Get<AppDbContext>().Users.Where(x => x.Email == "transport@demo-school.in").Select(x => x.Id).FirstAsync()).Result);
        await InSchoolAsync(s => s.Get<TransportLiveService>().DailyAsync(CancellationToken.None));
        Assert.Equal(once, await Notices());
    }

    private sealed record InboxRow(Guid Id, string Type, string Body, string? DataJson);
    private sealed record InboxPage(List<InboxRow> Items);

    [Fact]
    public async Task Leaving_school_ends_transport()
    {
        var admin = await api.ClientForAsync(Demo, "admin@demo-school.in");
        var rider = await InSchoolAsync(s => s.Get<AppDbContext>().StudentTransportMappings.Where(m => m.ToDate == null && m.Student.Status == StudentStatus.Active && m.Student.FirstName != "Aarav" && m.Student.FirstName != "Diya")
            .OrderBy(m => m.Student.AdmissionNumber).Select(m => new { m.Id, m.StudentId }).FirstAsync());
        await Ok<object>(admin.PostAsJsonAsync($"/api/v1/students/{rider.StudentId}/withdraw", new WithdrawStudentRequest(Today, "Moved abroad"), J));
        var to = await InSchoolAsync(s => s.Get<AppDbContext>().StudentTransportMappings.Where(m => m.Id == rider.Id).Select(m => m.ToDate).FirstAsync());
        Assert.Equal(Today, to);
    }
}
