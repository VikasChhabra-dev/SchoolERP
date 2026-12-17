using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SchoolERP.Application.Common;
using SchoolERP.Application.Fees;
using SchoolERP.Application.Library;
using SchoolERP.Application.People;
using SchoolERP.Domain.Enums;
using SchoolERP.Infrastructure.Persistence;

namespace SchoolERP.Tests.Integration;

/// <summary>
/// Phase 13 library against the demo school: ~40 titles, a term of loans, Aarav with a book due soon, Diya with one overdue,
/// two people waiting for "India After Gandhi", and "Treasure Island" held for Diya.
/// </summary>
public class LibraryTests(ApiFactory api) : IClassFixture<ApiFactory>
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

    private Task<Guid> StudentAsync(string first, string? last = null) => InSchoolAsync(s => s.Get<AppDbContext>().Students
        .Where(x => x.FirstName == first && (last == null || x.LastName == last)).Select(x => x.Id).FirstAsync());

    /// <summary>An active student with no books out and no fines (from the end of the class lists).</summary>
    private Task<Guid> FreeStudentAsync(int skip = 0) => InSchoolAsync(s =>
    {
        var db = s.Get<AppDbContext>();
        return db.StudentEnrollments.Where(e => e.IsCurrent && e.Student.Status == StudentStatus.Active && !db.BookIssues.Any(i => i.StudentId == e.StudentId)
                && !db.LibraryReservations.Any(r => r.StudentId == e.StudentId))
            .OrderByDescending(e => e.Section.Class.DisplayOrder).ThenByDescending(e => e.RollNumber).Select(e => e.StudentId).Skip(skip).FirstAsync();
    });

    private async Task<BookDetail> NewBookAsync(HttpClient lib, string title, int copies = 2, bool reference = false) =>
        await Ok<BookDetail>(lib.PostAsJsonAsync("/api/v1/library/books", new SaveBookRequest(null, title, "Test Author", null, "Testing", null, "T-1", "English", 2024, 300, reference, copies, null), J));

    private Task SetDueAsync(Guid loanId, DateOnly due) => InSchoolAsync(s => s.Get<AppDbContext>().BookIssues.Where(i => i.Id == loanId).ExecuteUpdateAsync(u => u.SetProperty(i => i.DueOn, due)));

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow + TimeSpan.FromHours(5.5));

    // ---------------- catalogue ----------------

    [Fact]
    public async Task Catalogue_keeps_copies_with_accession_numbers_and_imports_from_excel()
    {
        var lib = await api.ClientForAsync(Demo, "library@demo-school.in");
        var (code, _) = await Fail(lib.PostAsJsonAsync("/api/v1/library/books", new SaveBookRequest("9788173711467", "Bad ISBN", "X", null, null, null, null, null, null, null, false, 1, null), J));
        Assert.Equal(HttpStatusCode.BadRequest, code);

        var book = await Ok<BookDetail>(lib.PostAsJsonAsync("/api/v1/library/books", new SaveBookRequest("978-0-306-40615-7", "The Test Book", "A. Writer", "Pub", "Science", null, "S-9", "English", 2020, 350, false, 2, null), J));
        Assert.Equal((2, 2), (book.TotalCopies, book.AvailableCopies));
        Assert.All(book.Copies, c => Assert.Matches("^ACC\\d{5}$", c.AccessionNumber));
        book = await Ok<BookDetail>(lib.PostAsJsonAsync($"/api/v1/library/books/{book.Id}/copies", new AddCopiesRequest(1, ["SPECIAL-1"], null), J));
        Assert.Contains(book.Copies, c => c.AccessionNumber == "SPECIAL-1");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Fail(lib.PostAsJsonAsync($"/api/v1/library/books/{book.Id}/copies", new AddCopiesRequest(1, ["SPECIAL-1"], null), J))).Code);

        // A damaged copy stops counting as available; withdrawn stops counting at all.
        book = await Ok<BookDetail>(lib.PutAsJsonAsync($"/api/v1/library/copies/{book.Copies[0].Id}/status", new CopyStatusRequest(CopyStatus.Damaged, "Torn cover"), J));
        Assert.Equal((3, 2), (book.TotalCopies, book.AvailableCopies));
        book = await Ok<BookDetail>(lib.PutAsJsonAsync($"/api/v1/library/copies/{book.Copies[0].Id}/status", new CopyStatusRequest(CopyStatus.Withdrawn, null), J));
        Assert.Equal((2, 2), (book.TotalCopies, book.AvailableCopies));

        // Students browse and search (also by accession number) but can't edit.
        var student = await api.ClientForAsync(Demo, "student@demo-school.in");
        var found = await Ok<PagedResult<BookListItem>>(student.GetAsync("/api/v1/library/books?search=special-1"));
        Assert.Equal(book.Id, Assert.Single(found.Items).Id);
        Assert.Contains((await Ok<PagedResult<BookListItem>>(student.GetAsync("/api/v1/library/books?search=kalam"))).Items, b => b.Title == "Wings of Fire");
        Assert.Empty((await Ok<BookDetail>(student.GetAsync($"/api/v1/library/books/{book.Id}"))).Copies);
        Assert.Equal(HttpStatusCode.Forbidden, (await Fail(student.PostAsJsonAsync("/api/v1/library/books", new SaveBookRequest(null, "X", "Y", null, null, null, null, null, null, null, false, 1, null), J))).Code);
        Assert.Contains("Hindi", (await Ok<CatalogueFacets>(student.GetAsync("/api/v1/library/books/facets"))).Languages);

        // Excel: a new title and extra copies of an existing one.
        var xlsx = await InSchoolAsync(s => Task.FromResult(s.Get<ISpreadsheet>().Write([new Sheet("Books", CatalogService.ImportHeaders,
            [["Imported Title", "Import Author", "", "", "Fiction", "", "English", 2021, 199, "F-9", 2, "No"], ["Malgudi Days", "R. K. Narayan", "", "", "", "", "", "", "", "", 1, ""]])])));
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(xlsx);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        form.Add(file, "file", "books.xlsx");
        var result = await Ok<ImportBooksResult>(lib.PostAsync("/api/v1/library/books/import", form));
        Assert.Equal((1, 3), (result.Created, result.CopiesAdded));
        var malgudi = (await Ok<PagedResult<BookListItem>>(lib.GetAsync("/api/v1/library/books?search=Malgudi"))).Items.Single();
        Assert.Equal(4, malgudi.TotalCopies);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", (await lib.GetAsync("/api/v1/library/books/export")).Content.Headers.ContentType?.MediaType);

        // A title with a loan history can't be deleted; a fresh one can.
        var wings = (await Ok<PagedResult<BookListItem>>(lib.GetAsync("/api/v1/library/books?search=Wings"))).Items.Single();
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Fail(lib.DeleteAsync($"/api/v1/library/books/{wings.Id}"))).Code);
        Assert.Equal(HttpStatusCode.NoContent, (await lib.DeleteAsync($"/api/v1/library/books/{book.Id}")).StatusCode);
    }

    // ---------------- issue and return ----------------

    [Fact]
    public async Task Issue_and_return_enforce_limits_and_charge_fines_the_school_way()
    {
        var lib = await api.ClientForAsync(Demo, "library@demo-school.in");
        var sid = await FreeStudentAsync();
        var book = await NewBookAsync(lib, "Limits and Fines", 4);
        var reference = await NewBookAsync(lib, "Reference Only Atlas", 1, reference: true);
        var acc = book.Copies.Select(c => c.AccessionNumber).ToList();

        var borrower = await Ok<BorrowerView>(lib.GetAsync($"/api/v1/library/borrowers/student/{sid}"));
        Assert.True(borrower.CanBorrow);
        Assert.Equal(2, borrower.Limit);
        var found = await Ok<List<BorrowerView>>(lib.GetAsync($"/api/v1/library/borrowers?search={borrower.Code}"));
        Assert.Contains(found, b => b.StudentId == sid);

        var loan = await Ok<LoanView>(lib.PostAsJsonAsync("/api/v1/library/issue", new IssueRequest(acc[0].ToLower(), sid, null, null, null), J));
        Assert.True(loan.DueOn > Today && loan.DueOn.DayOfWeek != DayOfWeek.Sunday);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Fail(lib.PostAsJsonAsync("/api/v1/library/issue", new IssueRequest(acc[0], sid, null, null, null), J))).Code);
        var (code, body) = await Fail(lib.PostAsJsonAsync("/api/v1/library/issue", new IssueRequest(reference.Copies[0].AccessionNumber, sid, null, null, null), J));
        Assert.Contains("reference", body, StringComparison.OrdinalIgnoreCase);
        await Ok<LoanView>(lib.PostAsJsonAsync("/api/v1/library/issue", new IssueRequest(acc[1], sid, null, null, null), J));
        (code, body) = await Fail(lib.PostAsJsonAsync("/api/v1/library/issue", new IssueRequest(acc[2], sid, null, null, null), J));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, code);
        Assert.Contains("2 of 2", body);
        var detail = await Ok<BookDetail>(lib.GetAsync($"/api/v1/library/books/{book.Id}"));
        Assert.Equal(2, detail.AvailableCopies);

        // Returned five days late: ₹2 a day → ₹10, added to the fee account.
        await SetDueAsync(loan.Id, Today.AddDays(-5));
        var preview = await Ok<ReturnPreview>(lib.GetAsync($"/api/v1/library/return-preview?accession={acc[0]}"));
        Assert.Equal((5, 10m), (preview.DaysLate, preview.LateFine));
        Assert.True(preview.CanChargeAccount);
        var acct = await api.ClientForAsync(Demo, "accounts@demo-school.in");
        var before = await Ok<StudentFeeAccount>(acct.GetAsync($"/api/v1/fees/students/{sid}"));
        var ret = await Ok<ReturnResult>(lib.PostAsJsonAsync("/api/v1/library/return", new ReturnRequest(acc[0], false, null, null, "account", null), J));
        Assert.Equal((10m, "fee-account"), (ret.Fine, ret.FineStatus));
        var after = await Ok<StudentFeeAccount>(acct.GetAsync($"/api/v1/fees/students/{sid}"));
        Assert.Equal(before.Summary.Outstanding + 10, after.Summary.Outstanding);
        Assert.Contains(after.Demands, d => d.HeadName == "Library fine" && d.Gross == 10);

        // Overdue blocks borrowing; the lost book is charged at its price plus the late fine (paid at the library).
        var second = (await Ok<BorrowerView>(lib.GetAsync($"/api/v1/library/borrowers/student/{sid}"))).Loans.Single();
        await SetDueAsync(second.Id, Today.AddDays(-2));
        (code, body) = await Fail(lib.PostAsJsonAsync("/api/v1/library/issue", new IssueRequest(acc[2], sid, null, null, null), J));
        Assert.Contains("overdue", body);
        ret = await Ok<ReturnResult>(lib.PostAsJsonAsync("/api/v1/library/return", new ReturnRequest(second.AccessionNumber, true, "Lost", null, "paid", "Receipt LIB-9"), J));
        Assert.Equal(304m, ret.Fine);     // 300 + 2 days × 2
        Assert.Equal(BookIssueStatus.Lost, ret.Loan.Status);
        detail = await Ok<BookDetail>(lib.GetAsync($"/api/v1/library/books/{book.Id}"));
        Assert.Equal((3, 3), (detail.TotalCopies, detail.AvailableCopies));

        // Waiving needs a reason; a fine left for later shows as outstanding until settled.
        var staff = await InSchoolAsync(s => s.Get<AppDbContext>().Staff.Where(x => x.IsActive).Select(x => x.Id).FirstAsync());
        var staffLoan = await Ok<LoanView>(lib.PostAsJsonAsync("/api/v1/library/issue", new IssueRequest(acc[2], null, staff, EmployeeType.Staff, null), J));
        Assert.True(staffLoan.DueOn >= Today.AddDays(30));
        await SetDueAsync(staffLoan.Id, Today.AddDays(-3));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Fail(lib.PostAsJsonAsync("/api/v1/library/return", new ReturnRequest(acc[2], false, null, null, "account", null), J))).Code);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Fail(lib.PostAsJsonAsync("/api/v1/library/return", new ReturnRequest(acc[2], false, null, null, "waive", null), J))).Code);
        await Ok<ReturnResult>(lib.PostAsJsonAsync("/api/v1/library/return", new ReturnRequest(acc[2], false, null, null, "later", null), J));
        var fines = await Ok<List<FineRow>>(lib.GetAsync("/api/v1/library/fines"));
        var row = fines.Single(f => f.LoanId == staffLoan.Id);
        Assert.Equal(("due", 6m), (row.Status, row.Amount));
        row = await Ok<FineRow>(lib.PostAsJsonAsync($"/api/v1/library/fines/{row.ReturnId}/settle", new SettleFineRequest("waive", "Book returned through the office"), J));
        Assert.Equal("waived", row.Status);

        // A fine on the fee account can be waived only while unpaid there; it cancels the due.
        var feeFine = (await Ok<List<FineRow>>(lib.GetAsync("/api/v1/library/fines?outstanding=false"))).First(f => f.StudentId == sid && f.Status == "on fee account");
        await Ok<FineRow>(lib.PostAsJsonAsync($"/api/v1/library/fines/{feeFine.ReturnId}/settle", new SettleFineRequest("waive", "First time"), J));
        after = await Ok<StudentFeeAccount>(acct.GetAsync($"/api/v1/fees/students/{sid}"));
        Assert.Equal(before.Summary.Outstanding, after.Summary.Outstanding);

        var teacher = await api.ClientForAsync(Demo, "teacher@demo-school.in");
        Assert.Equal(HttpStatusCode.Forbidden, (await Fail(teacher.PostAsJsonAsync("/api/v1/library/issue", new IssueRequest(acc[3], sid, null, null, null), J))).Code);
    }

    // ---------------- renewals and reservations ----------------

    [Fact]
    public async Task Parents_renew_and_reserve_and_held_copies_wait_for_the_right_person()
    {
        var lib = await api.ClientForAsync(Demo, "library@demo-school.in");
        var parent = await api.ClientForAsync(Demo, "parent@demo-school.in");
        Guid aarav = await StudentAsync("Aarav", "Parent"), diya = await StudentAsync("Diya", "Parent");

        // Aarav's book: renewed once by the parent, not twice; the teacher can't renew it.
        var mine = await Ok<MyLibrary>(parent.GetAsync($"/api/v1/library/me?studentId={aarav}"));
        var wings = mine.Current.Single(l => l.Title == "Wings of Fire");
        Assert.True(wings.CanRenew);
        Assert.Contains(mine.Reservations, r => r.Title == "India After Gandhi" && r.Position == 2);
        var teacher = await api.ClientForAsync(Demo, "teacher@demo-school.in");
        Assert.Equal(HttpStatusCode.NotFound, (await Fail(teacher.PostAsync($"/api/v1/library/loans/{wings.Id}/renew", null))).Code);
        var renewed = await Ok<LoanView>(parent.PostAsync($"/api/v1/library/loans/{wings.Id}/renew", null));
        Assert.True(renewed.DueOn > wings.DueOn);
        Assert.Equal(1, renewed.Renewals);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Fail(parent.PostAsync($"/api/v1/library/loans/{wings.Id}/renew", null))).Code);

        // Diya's overdue book can't be renewed; "Treasure Island" is held for her and nobody else can take it.
        var dMine = await Ok<MyLibrary>(parent.GetAsync($"/api/v1/library/me?studentId={diya}"));
        var overdue = dMine.Current.Single();
        Assert.True(overdue.DaysOverdue > 0);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Fail(parent.PostAsync($"/api/v1/library/loans/{overdue.Id}/renew", null))).Code);
        var ready = dMine.Reservations.Single(r => r.Status == ReservationStatus.Ready);
        Assert.NotNull(ready.HeldCopy);
        var other = await FreeStudentAsync(1);
        Assert.Contains("kept aside", (await Fail(lib.PostAsJsonAsync("/api/v1/library/issue", new IssueRequest(ready.HeldCopy!, other, null, null, null), J))).Body);
        Assert.Contains((await Ok<Paged<InboxItemLite>>(parent.GetAsync("/api/v1/inbox?pageSize=50"))).Items, i => i.Type == "LIBRARY_RESERVATION_READY");

        // A new reservation from the parent; the copy comes back, is held for Diya, and the daily run releases it when not collected.
        var book = await NewBookAsync(lib, "Single Copy Story", 1);
        var someone = await FreeStudentAsync(2);
        var loan = await Ok<LoanView>(lib.PostAsJsonAsync("/api/v1/library/issue", new IssueRequest(book.Copies[0].AccessionNumber, someone, null, null, null), J));
        var res = await Ok<ReservationView>(parent.PostAsJsonAsync("/api/v1/library/reservations", new ReserveRequest(book.Id, diya, null, null), J));
        Assert.Equal((ReservationStatus.Waiting, 1), (res.Status, res.Position));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Fail(parent.PostAsJsonAsync("/api/v1/library/reservations", new ReserveRequest(book.Id, diya, null, null), J))).Code);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Fail(lib.PostAsync($"/api/v1/library/loans/{loan.Id}/renew", null))).Code);   // someone waiting
        var back = await Ok<ReturnResult>(lib.PostAsJsonAsync("/api/v1/library/return", new ReturnRequest(book.Copies[0].AccessionNumber, false, null, null, "none", null), J));
        Assert.Equal("Diya Parent", back.HoldFor);
        Assert.Equal(0, (await Ok<BookDetail>(lib.GetAsync($"/api/v1/library/books/{book.Id}"))).AvailableCopies);
        await InSchoolAsync(s => s.Get<AppDbContext>().LibraryReservations.Where(r => r.Id == res.Id).ExecuteUpdateAsync(u => u.SetProperty(r => r.ReadyUntil, Today.AddDays(-1))));
        await InSchoolAsync(s => s.Get<CirculationService>().DailyAsync(CancellationToken.None));
        Assert.Equal(1, (await Ok<BookDetail>(lib.GetAsync($"/api/v1/library/books/{book.Id}"))).AvailableCopies);
        Assert.DoesNotContain((await Ok<MyLibrary>(parent.GetAsync($"/api/v1/library/me?studentId={diya}"))).Reservations, r => r.Id == res.Id);

        // Reserving for another family's child isn't allowed.
        Assert.Equal(HttpStatusCode.Forbidden, (await Fail(parent.PostAsJsonAsync("/api/v1/library/reservations", new ReserveRequest(book.Id, someone, null, null), J))).Code);
    }

    // ---------------- self service, reports, reminders, TC ----------------

    [Fact]
    public async Task Everyone_sees_their_own_loans_and_the_desk_sees_reports_and_reminders()
    {
        var lib = await api.ClientForAsync(Demo, "library@demo-school.in");
        var student = await api.ClientForAsync(Demo, "student@demo-school.in");
        var teacher = await api.ClientForAsync(Demo, "teacher@demo-school.in");
        var parent = await api.ClientForAsync(Demo, "parent@demo-school.in");

        var mine = await Ok<MyLibrary>(student.GetAsync("/api/v1/library/me"));
        Assert.Equal("Aarav Parent", mine.Borrower);
        Assert.Contains(mine.Current, l => l.Title == "Wings of Fire");
        var tMine = await Ok<MyLibrary>(teacher.GetAsync("/api/v1/library/me"));
        Assert.Contains(tMine.Current, l => l.Title == "A Brief History of Time");
        Assert.Equal(5, tMine.Limit);
        var other = await FreeStudentAsync(3);
        Assert.Equal(HttpStatusCode.Forbidden, (await Fail(parent.GetAsync($"/api/v1/library/me?studentId={other}"))).Code);

        var summary = await Ok<LibrarySummary>(lib.GetAsync("/api/v1/library/summary"));
        Assert.True(summary.Titles >= 38 && summary.OnLoan >= 15 && summary.Overdue >= 1 && summary.Waiting >= 2 && summary.ReadyForPickup >= 1);
        Assert.NotEmpty(summary.Popular);
        var overdue = await Ok<PagedResult<LoanView>>(lib.GetAsync("/api/v1/library/loans?status=overdue"));
        Assert.All(overdue.Items, l => Assert.True(l.DaysOverdue > 0));
        Assert.Contains(overdue.Items, l => l.Borrower == "Diya Parent");
        var history = await Ok<PagedResult<LoanView>>(lib.GetAsync("/api/v1/library/loans?status=returned&search=Parent"));
        Assert.All(history.Items, l => Assert.NotNull(l.ReturnedOn));
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", (await lib.GetAsync("/api/v1/library/loans/export?status=overdue")).Content.Headers.ContentType?.MediaType);

        // Reminders: a manual one now, and the daily run's overdue notices (days 1, 3, 7, then weekly).
        Assert.True((await Ok<Dictionary<string, int>>(lib.PostAsync("/api/v1/library/remind-overdue", null)))["reminded"] >= 1);
        var diyaLoan = overdue.Items.First(l => l.Borrower == "Diya Parent");
        await SetDueAsync(diyaLoan.Id, Today.AddDays(-7));
        await InSchoolAsync(s => s.Get<CirculationService>().DailyAsync(CancellationToken.None));
        var inbox = await Ok<Paged<InboxItemLite>>(parent.GetAsync("/api/v1/inbox?pageSize=100"));
        Assert.Contains(inbox.Items, i => i.Type == "LIBRARY_OVERDUE" && i.Body.Contains("7 days"));
        Assert.Equal(BookIssueStatus.Overdue, await InSchoolAsync(s => s.Get<AppDbContext>().BookIssues.Where(i => i.Id == diyaLoan.Id).Select(i => i.Status).FirstAsync()));

        // Settings are validated; the teacher can't change them.
        var settings = await Ok<LibrarySettings>(lib.GetAsync("/api/v1/library/settings"));
        Assert.Equal(HttpStatusCode.BadRequest, (await Fail(lib.PutAsJsonAsync("/api/v1/library/settings", settings with { StudentMaxBooks = 0 }, J))).Code);
        Assert.Equal(HttpStatusCode.Forbidden, (await Fail(teacher.PutAsJsonAsync("/api/v1/library/settings", settings, J))).Code);
    }

    [Fact]
    public async Task A_transfer_certificate_needs_the_books_back()
    {
        var lib = await api.ClientForAsync(Demo, "library@demo-school.in");
        var admin = await api.ClientForAsync(Demo, "admin@demo-school.in");
        var fees = await Ok<FeeSettings>(admin.GetAsync("/api/v1/fees/settings"));
        await Ok<FeeSettings>(admin.PutAsJsonAsync("/api/v1/fees/settings", fees with { RequireClearanceForTc = false }, J));
        try
        {
            var sid = await FreeStudentAsync(4);
            var book = await NewBookAsync(lib, "Clearance Book", 1);
            await Ok<LoanView>(lib.PostAsJsonAsync("/api/v1/library/issue", new IssueRequest(book.Copies[0].AccessionNumber, sid, null, null, null), J));
            var req = new TransferStudentRequest(Today, "Family moving to Pune", "Pune Public School", true);
            var (code, body) = await Fail(admin.PostAsJsonAsync($"/api/v1/students/{sid}/transfer", req, J));
            Assert.Equal(HttpStatusCode.UnprocessableEntity, code);
            Assert.Contains("library book", body);
            await Ok<ReturnResult>(lib.PostAsJsonAsync("/api/v1/library/return", new ReturnRequest(book.Copies[0].AccessionNumber, false, null, null, "none", null), J));
            await Ok<StudentDetailLite>(admin.PostAsJsonAsync($"/api/v1/students/{sid}/transfer", req, J));
        }
        finally { await admin.PutAsJsonAsync("/api/v1/fees/settings", fees, J); }
    }

    private sealed record InboxItemLite(Guid Id, string Type, string Title, string Body);
    private sealed record Paged<T>(List<T> Items);
    private sealed record StudentDetailLite(Guid Id);
}
