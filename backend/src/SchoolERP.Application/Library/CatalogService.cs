using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Application.People;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Library;

/// <summary>The catalogue: titles, physical copies with accession numbers, Excel import/export.</summary>
public sealed class CatalogService(IAppDbContext db, LibraryAccess access, LibrarySettingsService settings, Borrowers borrowers, IValidator<SaveBookRequest> validator,
    ISpreadsheet sheets, IClock clock, Attendance.AttendanceCalendar calendar, CirculationService circulation)
{
    /// <summary>Keeps a title's copy counts in step with its saved copies (lost and withdrawn copies don't count). Call after saving copy changes.</summary>
    public static async Task RecountAsync(IAppDbContext db, Guid bookId, CancellationToken ct)
    {
        var book = await db.LibraryBooks.FirstAsync(b => b.Id == bookId, ct);
        var statuses = await db.LibraryBookCopies.Where(c => c.LibraryBookId == bookId).Select(c => c.Status).ToListAsync(ct);
        book.TotalCopies = statuses.Count(s => s is not (CopyStatus.Lost or CopyStatus.Withdrawn));
        book.AvailableCopies = statuses.Count(s => s == CopyStatus.Available);
    }

    public async Task<PagedResult<BookListItem>> ListAsync(string? search, string? category, bool availableOnly, int page, int pageSize, CancellationToken ct)
    {
        access.EnsureRead();
        pageSize = Math.Clamp(pageSize, 1, 100);
        var q = db.LibraryBooks.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            var digits = new string(term.Where(char.IsLetterOrDigit).ToArray());
            q = q.Where(b => b.Title.ToLower().Contains(term) || b.Author.ToLower().Contains(term) || (b.Isbn != null && b.Isbn.Replace("-", "").Contains(digits))
                || b.Copies.Any(c => c.AccessionNumber.ToLower() == term) || (b.Publisher != null && b.Publisher.ToLower().Contains(term)));
        }
        if (!string.IsNullOrWhiteSpace(category)) q = q.Where(b => b.Category == category);
        if (availableOnly) q = q.Where(b => b.AvailableCopies > 0);
        var total = await q.CountAsync(ct);
        var rows = await q.OrderBy(b => b.Title).Skip((Math.Max(page, 1) - 1) * pageSize).Take(pageSize)
            .Select(b => new BookListItem(b.Id, b.Title, b.Author, b.Isbn, b.Category, b.ShelfLocation, b.Language, b.TotalCopies, b.AvailableCopies,
                db.BookIssues.Count(i => i.LibraryBookId == b.Id && (i.Status == BookIssueStatus.Issued || i.Status == BookIssueStatus.Overdue)),
                db.LibraryReservations.Count(r => r.LibraryBookId == b.Id && (r.Status == ReservationStatus.Waiting || r.Status == ReservationStatus.Ready)), b.ReferenceOnly))
            .ToListAsync(ct);
        return new PagedResult<BookListItem>(rows, Math.Max(page, 1), pageSize, total);
    }

    public async Task<CatalogueFacets> FacetsAsync(CancellationToken ct)
    {
        access.EnsureRead();
        var cats = await db.LibraryBooks.AsNoTracking().Where(b => b.Category != null).Select(b => b.Category!).Distinct().OrderBy(c => c).ToListAsync(ct);
        var langs = await db.LibraryBooks.AsNoTracking().Where(b => b.Language != null).Select(b => b.Language!).Distinct().OrderBy(c => c).ToListAsync(ct);
        return new CatalogueFacets(cats, langs);
    }

    public async Task<BookDetail> GetAsync(Guid id, CancellationToken ct)
    {
        access.EnsureRead();
        var b = await db.LibraryBooks.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Book");
        var copies = await db.LibraryBookCopies.AsNoTracking().Where(c => c.LibraryBookId == id).OrderBy(c => c.AccessionNumber).ToListAsync(ct);
        var open = await db.BookIssues.AsNoTracking().Where(i => i.LibraryBookId == id && (i.Status == BookIssueStatus.Issued || i.Status == BookIssueStatus.Overdue)).ToListAsync(ct);
        var holds = await db.LibraryReservations.AsNoTracking().Where(r => r.LibraryBookId == id && r.Status == ReservationStatus.Ready && r.HeldCopyId != null).ToListAsync(ct);
        var students = await borrowers.StudentsAsync(open.Where(i => i.StudentId != null).Select(i => i.StudentId!.Value).Concat(holds.Where(h => h.StudentId != null).Select(h => h.StudentId!.Value)), ct);
        var employees = await borrowers.EmployeesAsync(open.Where(i => i.EmployeeId != null).Select(i => i.EmployeeId!.Value).Concat(holds.Where(h => h.EmployeeId != null).Select(h => h.EmployeeId!.Value)), ct);
        string NameOf(Guid? s, Guid? e) => s is { } sid && students.TryGetValue(sid, out var st) ? st.Name : e is { } eid && employees.TryGetValue(eid, out var em) ? em.Name : "—";
        var copyViews = copies.Select(c =>
        {
            var loan = open.FirstOrDefault(i => i.LibraryBookCopyId == c.Id);
            var hold = holds.FirstOrDefault(h => h.HeldCopyId == c.Id);
            return new CopyView(c.Id, c.AccessionNumber, c.Status, c.AcquiredOn, c.Notes, loan?.Id, loan is null ? null : NameOf(loan.StudentId, loan.EmployeeId), loan?.DueOn,
                hold is null ? null : NameOf(hold.StudentId, hold.EmployeeId));
        }).ToList();
        var circulation = access.CanManage ? await CirculationService.LoansForAsync(db, borrowers, await calendar.TodayAsync(ct), db.BookIssues.Where(i => i.LibraryBookId == id).OrderByDescending(i => i.IssuedOn).Take(15), ct) : [];
        var reservations = access.CanManage ? await CirculationService.ReservationsForAsync(db, borrowers, db.LibraryReservations.Where(r => r.LibraryBookId == id
            && (r.Status == ReservationStatus.Waiting || r.Status == ReservationStatus.Ready)), ct) : [];
        var times = await db.BookIssues.CountAsync(i => i.LibraryBookId == id, ct);
        return new BookDetail(b.Id, b.Isbn, b.Title, b.Author, b.Publisher, b.Category, b.Edition, b.ShelfLocation, b.Language, b.PublishedYear, b.Price, b.ReferenceOnly,
            b.TotalCopies, b.AvailableCopies, access.CanManage ? copyViews : [], circulation, reservations, times);
    }

    public async Task<BookDetail> CreateAsync(SaveBookRequest req, CancellationToken ct)
    {
        access.EnsureManage();
        await validator.ValidateAndThrowAsync(req, ct);
        var book = new LibraryBook();
        Apply(book, req);
        db.LibraryBooks.Add(book);
        await AddCopiesInternalAsync(book, req.Copies ?? Math.Max(1, req.AccessionNumbers?.Count ?? 0), req.AccessionNumbers, DateOnly.FromDateTime(clock.UtcNow), ct);
        await db.SaveChangesAsync(ct);
        return await GetAsync(book.Id, ct);
    }

    public async Task<BookDetail> UpdateAsync(Guid id, SaveBookRequest req, CancellationToken ct)
    {
        access.EnsureManage();
        await validator.ValidateAndThrowAsync(req, ct);
        var book = await db.LibraryBooks.FirstOrDefaultAsync(b => b.Id == id, ct) ?? throw new NotFoundException("Book");
        Apply(book, req);
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        access.EnsureManage();
        var book = await db.LibraryBooks.FirstOrDefaultAsync(b => b.Id == id, ct) ?? throw new NotFoundException("Book");
        if (await db.BookIssues.AnyAsync(i => i.LibraryBookId == id && (i.Status == BookIssueStatus.Issued || i.Status == BookIssueStatus.Overdue), ct))
            throw new BusinessRuleException("Copies of this book are on loan. Take them back first.");
        if (await db.BookIssues.AnyAsync(i => i.LibraryBookId == id, ct))
            throw new BusinessRuleException("This book has a loan history. Withdraw its copies instead of deleting it.");
        foreach (var r in await db.LibraryReservations.Where(r => r.LibraryBookId == id && (r.Status == ReservationStatus.Waiting || r.Status == ReservationStatus.Ready)).ToListAsync(ct))
        { r.Status = ReservationStatus.Cancelled; r.ClosedAt = clock.UtcNow; }
        db.LibraryBookCopies.RemoveRange(await db.LibraryBookCopies.Where(c => c.LibraryBookId == id).ToListAsync(ct));
        book.TotalCopies = 0; book.AvailableCopies = 0;
        db.LibraryBooks.Remove(book);
        await db.SaveChangesAsync(ct);
    }

    public async Task<BookDetail> AddCopiesAsync(Guid id, AddCopiesRequest req, CancellationToken ct)
    {
        access.EnsureManage();
        if (req.Count is < 1 or > 200 && (req.AccessionNumbers?.Count ?? 0) == 0) throw new BusinessRuleException("Add between 1 and 200 copies.");
        var book = await db.LibraryBooks.FirstOrDefaultAsync(b => b.Id == id, ct) ?? throw new NotFoundException("Book");
        await AddCopiesInternalAsync(book, req.Count, req.AccessionNumbers, req.AcquiredOn ?? DateOnly.FromDateTime(clock.UtcNow), ct);
        await db.SaveChangesAsync(ct);
        await RecountAsync(db, id, ct);
        await db.SaveChangesAsync(ct);
        await circulation.PromoteAsync(id, ct);
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    /// <summary>Mark a copy damaged, withdrawn or available again (not while it is on loan).</summary>
    public async Task<BookDetail> SetCopyStatusAsync(Guid copyId, CopyStatusRequest req, CancellationToken ct)
    {
        access.EnsureManage();
        var copy = await db.LibraryBookCopies.FirstOrDefaultAsync(c => c.Id == copyId, ct) ?? throw new NotFoundException("Copy");
        if (copy.Status == CopyStatus.Issued) throw new BusinessRuleException("This copy is on loan. Take it back first.");
        if (req.Status is CopyStatus.Issued or CopyStatus.OnHold) throw new BusinessRuleException("Copies are issued and held from the desk.");
        if (copy.Status == CopyStatus.OnHold)
            foreach (var r in await db.LibraryReservations.Where(r => r.HeldCopyId == copyId && r.Status == ReservationStatus.Ready).ToListAsync(ct))
            { r.Status = ReservationStatus.Waiting; r.HeldCopyId = null; r.ReadyUntil = null; }
        copy.Status = req.Status;
        copy.Notes = string.IsNullOrWhiteSpace(req.Notes) ? copy.Notes : req.Notes.Trim();
        await db.SaveChangesAsync(ct);
        await RecountAsync(db, copy.LibraryBookId, ct);
        await db.SaveChangesAsync(ct);
        if (req.Status == CopyStatus.Available) await circulation.PromoteAsync(copy.LibraryBookId, ct);
        await db.SaveChangesAsync(ct);
        return await GetAsync(copy.LibraryBookId, ct);
    }

    private static void Apply(LibraryBook b, SaveBookRequest r)
    {
        static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        b.Isbn = Blank(r.Isbn)?.Replace(" ", "");
        b.Title = r.Title.Trim(); b.Author = r.Author.Trim();
        b.Publisher = Blank(r.Publisher); b.Category = Blank(r.Category); b.Edition = Blank(r.Edition); b.ShelfLocation = Blank(r.ShelfLocation);
        b.Language = Blank(r.Language); b.PublishedYear = r.PublishedYear; b.Price = r.Price; b.ReferenceOnly = r.ReferenceOnly;
    }

    private async Task AddCopiesInternalAsync(LibraryBook book, int count, IReadOnlyList<string>? accessions, DateOnly acquired, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        var wanted = (accessions ?? []).Select(a => a.Trim().ToUpperInvariant()).Where(a => a.Length > 0).ToList();
        if (wanted.Count != wanted.Distinct().Count()) throw new BusinessRuleException("The same accession number is listed twice.");
        if (wanted.Any(a => a.Length > 30)) throw new BusinessRuleException("Accession numbers have at most 30 characters.");
        var taken = await db.LibraryBookCopies.Where(c => wanted.Contains(c.AccessionNumber)).Select(c => c.AccessionNumber).ToListAsync(ct);
        if (taken.Count > 0) throw new BusinessRuleException($"Accession number {taken[0]} is already used.");
        var existing = await db.LibraryBookCopies.Where(c => c.AccessionNumber.StartsWith(s.AccessionPrefix)).Select(c => c.AccessionNumber).ToListAsync(ct);
        existing.AddRange(db.LibraryBookCopies.Local.Select(c => c.AccessionNumber));
        var total = Math.Max(count, wanted.Count);
        for (var i = 0; i < total; i++)
        {
            var acc = i < wanted.Count ? wanted[i] : LibraryMath.NextAccession(s.AccessionPrefix, existing);
            existing.Add(acc);
            var copy = new LibraryBookCopy { LibraryBookId = book.Id, AccessionNumber = acc, AcquiredOn = acquired };
            db.LibraryBookCopies.Add(copy);
            book.Copies.Add(copy);
        }
        book.TotalCopies += total;
        book.AvailableCopies += total;
    }

    // ---------------- Excel ----------------

    public static readonly string[] ImportHeaders = ["Title", "Author", "ISBN", "Publisher", "Category", "Edition", "Language", "Year", "Price", "Shelf", "Copies", "Reference only"];

    public byte[] Template() => sheets.Write([new Sheet("Books", ImportHeaders, [["Wings of Fire", "A. P. J. Abdul Kalam", "9788173711466", "Universities Press", "Biography", "", "English", 1999, 295, "B-2", 3, "No"]],
        ["One row per title. Copies get the next accession numbers. An existing title (same ISBN, or same title and author) gets the extra copies."])]);

    public async Task<ImportBooksResult> ImportAsync(Stream xlsx, CancellationToken ct)
    {
        access.EnsureManage();
        var rows = sheets.Read(xlsx, 5000);
        var errors = new List<string>();
        int created = 0, added = 0;
        var parsed = new List<(int Row, SaveBookRequest Req)>();
        foreach (var (row, cells) in rows)
        {
            string? C(string h) => cells.TryGetValue(h, out var v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : null;
            int? I(string h) => int.TryParse(C(h), out var n) ? n : null;
            decimal? D(string h) => decimal.TryParse(C(h), out var n) ? n : null;
            var req = new SaveBookRequest(C("ISBN"), C("Title") ?? "", C("Author") ?? "", C("Publisher"), C("Category"), C("Edition"), C("Shelf"), C("Language"), I("Year"), D("Price"),
                (C("Reference only") ?? "").StartsWith("y", StringComparison.OrdinalIgnoreCase), I("Copies") ?? 1, null);
            var v = await validator.ValidateAsync(req, ct);
            if (!v.IsValid) { errors.Add($"Row {row}: {v.Errors[0].ErrorMessage}"); continue; }
            parsed.Add((row, req));
        }
        if (errors.Count > 0) return new ImportBooksResult(0, 0, errors.Take(50).ToList());
        var today = DateOnly.FromDateTime(clock.UtcNow);
        foreach (var (_, req) in parsed)
        {
            var isbn = req.Isbn?.Replace(" ", "");
            var book = isbn is not null ? await db.LibraryBooks.Include(b => b.Copies).FirstOrDefaultAsync(b => b.Isbn == isbn, ct) : null;
            book ??= db.LibraryBooks.Local.FirstOrDefault(b => (isbn != null && b.Isbn == isbn) || (b.Title == req.Title.Trim() && b.Author == req.Author.Trim()));
            book ??= await db.LibraryBooks.Include(b => b.Copies).FirstOrDefaultAsync(b => b.Title == req.Title.Trim() && b.Author == req.Author.Trim(), ct);
            if (book is null) { book = new LibraryBook(); Apply(book, req); db.LibraryBooks.Add(book); created++; }
            var n = Math.Max(0, req.Copies ?? 1);
            if (n > 0) await AddCopiesInternalAsync(book, n, null, today, ct);
            added += n;
        }
        await db.SaveChangesAsync(ct);
        return new ImportBooksResult(created, added, []);
    }

    public async Task<byte[]> ExportAsync(CancellationToken ct)
    {
        access.EnsureManage();
        var books = await db.LibraryBooks.AsNoTracking().OrderBy(b => b.Title)
            .Select(b => new { b.Title, b.Author, b.Isbn, b.Publisher, b.Category, b.Edition, b.Language, b.PublishedYear, b.Price, b.ShelfLocation, b.TotalCopies, b.AvailableCopies, b.ReferenceOnly }).ToListAsync(ct);
        var copies = await db.LibraryBookCopies.AsNoTracking().OrderBy(c => c.AccessionNumber)
            .Select(c => new { c.AccessionNumber, c.LibraryBook.Title, c.LibraryBook.Author, c.Status, c.AcquiredOn, c.Notes }).ToListAsync(ct);
        return sheets.Write([
            new Sheet("Titles", ["Title", "Author", "ISBN", "Publisher", "Category", "Edition", "Language", "Year", "Price", "Shelf", "Copies", "Available", "Reference only"],
                books.Select(b => (IReadOnlyList<object?>)[b.Title, b.Author, b.Isbn, b.Publisher, b.Category, b.Edition, b.Language, b.PublishedYear, b.Price, b.ShelfLocation, b.TotalCopies, b.AvailableCopies, b.ReferenceOnly ? "Yes" : "No"]).ToList()),
            new Sheet("Copies", ["Accession", "Title", "Author", "Status", "Acquired", "Notes"],
                copies.Select(c => (IReadOnlyList<object?>)[c.AccessionNumber, c.Title, c.Author, c.Status.ToString(), c.AcquiredOn?.ToString("yyyy-MM-dd"), c.Notes]).ToList()),
        ]);
    }
}
