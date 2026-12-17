using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Application.Library;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Infrastructure.Persistence;

/// <summary>
/// Demo library: about forty titles in English and Hindi (reference books included), a few hundred copies, a term of loans
/// through the real desk (on time, late with fines paid, added to the fee account and waived, one lost), books out now
/// (Aarav's due soon, Diya's overdue), a reservation waiting and one ready for pickup, and the demo teacher's loan.
/// </summary>
internal static class LibraryDemoSeeder
{
    private static readonly TimeSpan Ist = TimeSpan.FromHours(5.5);
    private static void At(DateOnly day, int hour = 11) => SystemClock.SeedOverride.Value = DateTime.SpecifyKind(day.ToDateTime(new TimeOnly(hour, 0)) - Ist, DateTimeKind.Utc);

    private static readonly (string Title, string Author, string? Isbn, string Publisher, string Category, string Lang, int Year, decimal Price, string Shelf, int Copies, bool Ref)[] Books =
    [
        ("Wings of Fire", "A. P. J. Abdul Kalam", "9788173711466", "Universities Press", "Biography", "English", 1999, 295, "B-1", 4, false),
        ("Malgudi Days", "R. K. Narayan", "9780143039655", "Penguin India", "Fiction", "English", 1943, 250, "F-3", 3, false),
        ("The Room on the Roof", "Ruskin Bond", "9780143333494", "Penguin India", "Fiction", "English", 1956, 199, "F-1", 3, false),
        ("The Blue Umbrella", "Ruskin Bond", "9788129103727", "Rupa Publications", "Fiction", "English", 1980, 125, "F-1", 4, false),
        ("Panchatantra Stories", "Vishnu Sharma", null, "Amar Chitra Katha", "Children", "English", 2010, 180, "C-1", 5, false),
        ("Tenali Raman", "Anant Pai", null, "Amar Chitra Katha", "Children", "English", 2008, 90, "C-1", 4, false),
        ("Harry Potter and the Philosopher's Stone", "J. K. Rowling", "9781408855652", "Bloomsbury", "Fiction", "English", 1997, 399, "F-5", 3, false),
        ("Matilda", "Roald Dahl", "9780142410370", "Puffin", "Children", "English", 1988, 299, "C-2", 3, false),
        ("The Diary of a Young Girl", "Anne Frank", "9780553296983", "Bantam", "Biography", "English", 1947, 225, "B-2", 2, false),
        ("Swami and Friends", "R. K. Narayan", "9788185986005", "Indian Thought Publications", "Fiction", "English", 1935, 175, "F-3", 3, false),
        ("Ignited Minds", "A. P. J. Abdul Kalam", "9780143029823", "Penguin India", "Non-fiction", "English", 2002, 250, "N-1", 2, false),
        ("A Brief History of Time", "Stephen Hawking", "9780553380163", "Bantam", "Science", "English", 1988, 450, "S-1", 2, false),
        ("The Story of My Experiments with Truth", "M. K. Gandhi", "9788172345280", "Navajivan", "Biography", "English", 1927, 120, "B-2", 3, false),
        ("Discovery of India", "Jawaharlal Nehru", "9780143031031", "Penguin India", "History", "English", 1946, 499, "H-1", 2, false),
        ("Godaan", "Munshi Premchand", null, "Rajkamal Prakashan", "Fiction", "Hindi", 1936, 250, "HI-1", 3, false),
        ("Idgah aur Anya Kahaniyan", "Munshi Premchand", null, "Rajkamal Prakashan", "Children", "Hindi", 1933, 120, "HI-1", 4, false),
        ("Panchatantra ki Kahaniyan", "Vishnu Sharma", null, "Diamond Books", "Children", "Hindi", 2012, 150, "HI-2", 3, false),
        ("Madhushala", "Harivansh Rai Bachchan", null, "Rajpal & Sons", "Poetry", "Hindi", 1935, 150, "HI-2", 2, false),
        ("Chandrakanta", "Devaki Nandan Khatri", null, "Diamond Books", "Fiction", "Hindi", 1888, 300, "HI-1", 2, false),
        ("Rashmirathi", "Ramdhari Singh Dinkar", null, "Lokbharti Prakashan", "Poetry", "Hindi", 1952, 175, "HI-2", 2, false),
        ("NCERT Mathematics Exemplar Class 10", "NCERT", null, "NCERT", "Textbook", "English", 2019, 140, "T-10", 6, false),
        ("NCERT Science Exemplar Class 9", "NCERT", null, "NCERT", "Textbook", "English", 2019, 130, "T-9", 6, false),
        ("R. D. Sharma Mathematics Class 8", "R. D. Sharma", null, "Dhanpat Rai", "Textbook", "English", 2022, 525, "T-8", 4, false),
        ("Lakhmir Singh Physics Class 10", "Lakhmir Singh & Manjit Kaur", null, "S. Chand", "Textbook", "English", 2022, 499, "T-10", 4, false),
        ("Oxford Student Atlas for India", "Oxford University Press", "9780199486410", "Oxford University Press", "Reference", "English", 2019, 395, "R-1", 3, true),
        ("Oxford Advanced Learner's Dictionary", "A. S. Hornby", "9780194798495", "Oxford University Press", "Reference", "English", 2020, 850, "R-1", 2, true),
        ("Children's Encyclopedia", "Om Books Editorial Team", "9789381607695", "Om Books", "Reference", "English", 2018, 699, "R-2", 2, true),
        ("Lucent's General Knowledge", "Lucent", null, "Lucent Publications", "Reference", "English", 2023, 285, "R-2", 2, true),
        ("Gitanjali", "Rabindranath Tagore", "9788171676873", "Rupa Publications", "Poetry", "English", 1910, 150, "P-1", 2, false),
        ("The Jungle Book", "Rudyard Kipling", "9780141325293", "Puffin Classics", "Children", "English", 1894, 199, "C-2", 3, false),
        ("Alice's Adventures in Wonderland", "Lewis Carroll", "9780141321073", "Puffin Classics", "Children", "English", 1865, 199, "C-2", 2, false),
        ("Treasure Island", "Robert Louis Stevenson", "9780141321004", "Puffin Classics", "Fiction", "English", 1883, 199, "F-4", 2, false),
        ("Sudha Murty: How I Taught My Grandmother to Read", "Sudha Murty", "9780143333623", "Puffin India", "Children", "English", 2004, 199, "C-3", 3, false),
        ("Grandma's Bag of Stories", "Sudha Murty", "9780143333623", "Puffin India", "Children", "English", 2012, 250, "C-3", 3, false),
        ("India After Gandhi", "Ramachandra Guha", "9780330505543", "Picador", "History", "English", 2007, 699, "H-1", 1, false),
        ("Physics for Young Minds", "Rakesh Arora", null, "Arya Publications", "Science", "English", 2021, 320, "S-1", 2, false),
        ("Learn Python the Fun Way", "Sanjay Mehta", null, "BPB Publications", "Computers", "English", 2023, 450, "CS-1", 2, false),
        ("Punjabi Lok Kahaniyan", "Gurbachan Singh", null, "Lokgeet Parkashan", "Children", "Punjabi", 2015, 160, "PU-1", 2, false),
    ];

    public static async Task SeedAsync(ScopeExtensions.SchoolScope scope, CancellationToken ct)
    {
        var db = scope.Get<AppDbContext>();
        var ctx = scope.Get<ExecutionContextOverride>();
        var librarian = await db.Users.Where(u => u.Email == "library@demo-school.in").Select(u => u.Id).FirstAsync(ct);
        var today = DateOnly.FromDateTime(DateTime.UtcNow + Ist);
        var start = today.AddDays(-75);
        try
        {
            ctx.ActAs(librarian);
            At(start.AddDays(-20));
            var catalog = scope.Get<CatalogService>();
            var titles = new Dictionary<string, Guid>();
            foreach (var b in Books)
            {
                var isbn = b.Isbn is not null && LibraryMath.IsValidIsbn(b.Isbn) && !titles.ContainsKey("isbn:" + b.Isbn) ? b.Isbn : null;
                var d = await catalog.CreateAsync(new SaveBookRequest(isbn, b.Title, b.Author, b.Publisher, b.Category, null, b.Shelf, b.Lang, b.Year, b.Price, b.Ref, b.Copies, null), ct);
                titles[b.Title] = d.Id;
                if (isbn is not null) titles["isbn:" + isbn] = d.Id;
            }
            var lendable = Books.Where(b => !b.Ref).Select(b => b.Title).ToList();

            // Borrowers: students across classes, the demo children, and a few teachers.
            var students = await db.StudentEnrollments.Where(e => e.IsCurrent && e.AcademicSession.IsCurrent && e.Student.Status == StudentStatus.Active)
                .OrderBy(e => e.Section.Class.DisplayOrder).ThenBy(e => e.Section.Name).ThenBy(e => e.RollNumber).Select(e => new { e.StudentId, e.Student.FirstName, e.Student.LastName }).ToListAsync(ct);
            var aarav = students.First(s => s.FirstName == "Aarav" && s.LastName == "Parent").StudentId;
            var diya = students.First(s => s.FirstName == "Diya" && s.LastName == "Parent").StudentId;
            var demoTeacherUser = await db.Users.Where(u => u.Email == "teacher@demo-school.in").Select(u => u.Id).FirstAsync(ct);
            var demoTeacher = await db.Teachers.Where(t => t.UserId == demoTeacherUser).Select(t => t.Id).FirstOrDefaultAsync(ct);
            var teachers = await db.Teachers.Where(t => t.IsActive).OrderBy(t => t.FullName).Select(t => t.Id).Take(4).ToListAsync(ct);
            var desk = scope.Get<CirculationService>();
            var rnd = new Random(1313);

            async Task<string> FreeCopyAsync(string title) =>
                await db.LibraryBookCopies.Where(c => c.LibraryBookId == titles[title] && c.Status == CopyStatus.Available).OrderBy(c => c.AccessionNumber).Select(c => c.AccessionNumber).FirstAsync(ct);

            // A term of returned loans: most on time, some late.
            var pool = students.Where(s => s.StudentId != aarav && s.StudentId != diya).Select(s => s.StudentId).ToList();
            var k = 0;
            for (var day = start; day < today.AddDays(-20); day = day.AddDays(3))
            {
                for (var j = 0; j < 4; j++)
                {
                    var title = lendable[rnd.Next(lendable.Count)];
                    if (!await db.LibraryBookCopies.AnyAsync(c => c.LibraryBookId == titles[title] && c.Status == CopyStatus.Available, ct)) continue;
                    var who = pool[(k++ * 7) % pool.Count];
                    At(day, 10 + j);
                    LoanView loan;
                    try { loan = await desk.IssueAsync(new IssueRequest(await FreeCopyAsync(title), who, null, null, null), ct); }
                    catch (BusinessRuleException) { continue; }
                    var late = k % 9 == 0 ? 6 : k % 13 == 0 ? 3 : 0;
                    At(loan.DueOn.AddDays(late == 0 ? -rnd.Next(0, 5) : late), 13);
                    var fine = late == 0 ? "none" : k % 2 == 0 ? "paid" : "account";
                    await desk.ReturnAsync(new ReturnRequest(loan.AccessionNumber, false, null, null, fine, fine == "paid" ? $"Cash, library receipt LIB-{100 + k}" : null), ct);
                }
            }

            // One waived fine and one lost book.
            At(today.AddDays(-30));
            var waive = await desk.IssueAsync(new IssueRequest(await FreeCopyAsync("Matilda"), pool[3], null, null, null), ct);
            At(waive.DueOn.AddDays(4));
            await desk.ReturnAsync(new ReturnRequest(waive.AccessionNumber, false, null, null, "waive", "Student was ill (medical note seen)"), ct);
            At(today.AddDays(-40));
            var lost = await desk.IssueAsync(new IssueRequest(await FreeCopyAsync("The Blue Umbrella"), pool[11], null, null, null), ct);
            At(today.AddDays(-12));
            await desk.ReturnAsync(new ReturnRequest(lost.AccessionNumber, true, "Lost on the school bus", null, "account", null), ct);

            // Out now.
            At(today.AddDays(-11));
            await desk.IssueAsync(new IssueRequest(await FreeCopyAsync("Wings of Fire"), aarav, null, null, null), ct);
            At(today.AddDays(-19));
            await desk.IssueAsync(new IssueRequest(await FreeCopyAsync("Grandma's Bag of Stories"), diya, null, null, null), ct);
            for (var i = 0; i < 14; i++)
            {
                At(today.AddDays(-rnd.Next(1, 25)), 10 + i % 5);
                var title = lendable[(i * 5 + 3) % lendable.Count];
                if (!await db.LibraryBookCopies.AnyAsync(c => c.LibraryBookId == titles[title] && c.Status == CopyStatus.Available, ct)) continue;
                try { await desk.IssueAsync(new IssueRequest(await FreeCopyAsync(title), pool[(i * 11 + 5) % pool.Count], null, null, null), ct); }
                catch (BusinessRuleException) { }
            }
            foreach (var t in teachers.Where(t => t != demoTeacher).Take(2))
            {
                At(today.AddDays(-8));
                await desk.IssueAsync(new IssueRequest(await FreeCopyAsync("Ignited Minds"), null, t, EmployeeType.Teacher, null), ct);
            }
            if (demoTeacher != Guid.Empty)
            {
                At(today.AddDays(-6));
                await desk.IssueAsync(new IssueRequest(await FreeCopyAsync("A Brief History of Time"), null, demoTeacher, EmployeeType.Teacher, null), ct);
            }

            // Reservations: the only copy of "India After Gandhi" is out; two people wait. "Treasure Island" comes back and is held.
            At(today.AddDays(-5));
            await desk.IssueAsync(new IssueRequest(await FreeCopyAsync("India After Gandhi"), pool[20], null, null, null), ct);
            At(today.AddDays(-5), 12);
            await desk.ReserveAsync(new ReserveRequest(titles["India After Gandhi"], pool[21], null, null), ct);
            At(today.AddDays(-4), 16);
            await desk.ReserveAsync(new ReserveRequest(titles["India After Gandhi"], aarav, null, null), ct);
            var ti = new List<string>();
            while (await db.LibraryBookCopies.AnyAsync(c => c.LibraryBookId == titles["Treasure Island"] && c.Status == CopyStatus.Available, ct))
                ti.Add((await desk.IssueAsync(new IssueRequest(await FreeCopyAsync("Treasure Island"), pool[30 + ti.Count], null, null, null), ct)).AccessionNumber);
            await desk.ReserveAsync(new ReserveRequest(titles["Treasure Island"], diya, null, null), ct);
            At(today.AddDays(-1));
            await desk.ReturnAsync(new ReturnRequest(ti[0], false, null, null, "none", null), ct);
        }
        finally
        {
            SystemClock.SeedOverride.Value = null;
            ctx.ActAs(null);
        }
    }
}
