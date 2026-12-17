using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Attendance;
using SchoolERP.Application.Common;
using SchoolERP.Application.Fees;
using SchoolERP.Application.People;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Library;

/// <summary>The issue desk: lend, take back, renew, fines, reservations, reminders, and each borrower's own view.</summary>
public sealed class CirculationService(IAppDbContext db, LibraryAccess access, LibrarySettingsService settings, Borrowers borrowers, AttendanceCalendar calendar,
    NotificationQueue notices, ModuleFeeLink fees, ISpreadsheet sheets, IClock clock)
{
    private static readonly BookIssueStatus[] OpenStatuses = [BookIssueStatus.Issued, BookIssueStatus.Overdue];

    // ---------------- projections ----------------

    public static async Task<List<LoanView>> LoansForAsync(IAppDbContext db, Borrowers borrowers, DateOnly today, IQueryable<BookIssue> query, CancellationToken ct, int maxRenewals = 1)
    {
        var rows = await query.AsNoTracking().Select(i => new
        {
            i.Id, i.LibraryBookId, i.LibraryBook.Title, i.LibraryBook.Author, i.LibraryBookCopy.AccessionNumber, i.StudentId, i.EmployeeId, i.IssuedOn, i.DueOn,
            i.Renewals, i.Status, Ret = i.Return == null ? null : new { i.Return.ReturnedOn, i.Return.FineAmount, i.Return.FinePaid, i.Return.FineWaived, i.Return.FeeDemandId },
            Waiting = db.LibraryReservations.Any(r => r.LibraryBookId == i.LibraryBookId && r.Status == ReservationStatus.Waiting)
        }).ToListAsync(ct);
        var students = await borrowers.StudentsAsync(rows.Where(r => r.StudentId != null).Select(r => r.StudentId!.Value), ct);
        var employees = await borrowers.EmployeesAsync(rows.Where(r => r.EmployeeId != null).Select(r => r.EmployeeId!.Value), ct);
        return rows.Select(r =>
        {
            var who = r.StudentId is { } s && students.TryGetValue(s, out var st) ? st : r.EmployeeId is { } e && employees.TryGetValue(e, out var em) ? em : null;
            var open = OpenStatuses.Contains(r.Status);
            var fineStatus = r.Ret is null || r.Ret.FineAmount == 0 ? null : r.Ret.FineWaived ? "waived" : r.Ret.FinePaid ? "paid" : r.Ret.FeeDemandId != null ? "fee-account" : "due";
            return new LoanView(r.Id, r.LibraryBookId, r.Title, r.Author, r.AccessionNumber, who?.Name ?? "—", who?.Detail, r.StudentId, r.EmployeeId, r.IssuedOn, r.DueOn,
                open ? Math.Max(0, today.DayNumber - r.DueOn.DayNumber) : 0, r.Renewals, open && r.DueOn < today ? BookIssueStatus.Overdue : r.Status, r.Ret?.ReturnedOn,
                r.Ret?.FineAmount ?? 0, fineStatus, open && r.DueOn >= today && r.Renewals < maxRenewals && !r.Waiting);
        }).ToList();
    }

    public static async Task<List<ReservationView>> ReservationsForAsync(IAppDbContext db, Borrowers borrowers, IQueryable<LibraryReservation> query, CancellationToken ct)
    {
        var rows = await query.AsNoTracking().OrderBy(r => r.CreatedAt).Select(r => new
        {
            r.Id, r.LibraryBookId, r.LibraryBook.Title, r.StudentId, r.EmployeeId, r.Status, r.CreatedAt, r.ReadyUntil,
            Held = db.LibraryBookCopies.Where(c => c.Id == r.HeldCopyId).Select(c => c.AccessionNumber).FirstOrDefault(),
            Ahead = db.LibraryReservations.Count(o => o.LibraryBookId == r.LibraryBookId && o.Status == ReservationStatus.Waiting && o.CreatedAt < r.CreatedAt)
        }).ToListAsync(ct);
        var students = await borrowers.StudentsAsync(rows.Where(r => r.StudentId != null).Select(r => r.StudentId!.Value), ct);
        var employees = await borrowers.EmployeesAsync(rows.Where(r => r.EmployeeId != null).Select(r => r.EmployeeId!.Value), ct);
        return rows.Select(r =>
        {
            var who = r.StudentId is { } s && students.TryGetValue(s, out var st) ? st : r.EmployeeId is { } e && employees.TryGetValue(e, out var em) ? em : null;
            return new ReservationView(r.Id, r.LibraryBookId, r.Title, who?.Name ?? "—", who?.Detail, r.Status, r.CreatedAt, r.Status == ReservationStatus.Waiting ? r.Ahead + 1 : 0, r.Held, r.ReadyUntil);
        }).ToList();
    }

    private async Task<List<LoanView>> LoanViewsAsync(IQueryable<BookIssue> q, CancellationToken ct) =>
        await LoansForAsync(db, borrowers, await calendar.TodayAsync(ct), q, ct, (await settings.GetAsync(ct)).MaxRenewals);

    // ---------------- borrowers ----------------

    public async Task<IReadOnlyList<BorrowerView>> SearchBorrowersAsync(string term, CancellationToken ct)
    {
        access.EnsureManage();
        if (string.IsNullOrWhiteSpace(term) || term.Trim().Length < 2) return [];
        var t = term.Trim().ToLower();
        var session = await db.AcademicSessions.Where(s => s.IsCurrent).Select(s => (Guid?)s.Id).FirstOrDefaultAsync(ct);
        var students = await db.StudentEnrollments.AsNoTracking().Where(e => e.IsCurrent && e.AcademicSessionId == session && e.Student.Status == StudentStatus.Active
                && ((e.Student.FirstName + " " + (e.Student.LastName ?? "")).ToLower().Contains(t) || e.Student.AdmissionNumber.ToLower() == t))
            .OrderBy(e => e.Section.Class.DisplayOrder).ThenBy(e => e.Student.FirstName).Select(e => e.StudentId).Take(15).ToListAsync(ct);
        var teachers = await db.Teachers.AsNoTracking().Where(e => e.IsActive && (e.FullName.ToLower().Contains(t) || e.EmployeeCode.ToLower() == t)).Select(e => e.Id).Take(8).ToListAsync(ct);
        var staff = await db.Staff.AsNoTracking().Where(e => e.IsActive && (e.FullName.ToLower().Contains(t) || e.EmployeeCode.ToLower() == t)).Select(e => e.Id).Take(8).ToListAsync(ct);
        var list = new List<BorrowerView>();
        foreach (var s in students) list.Add(await BorrowerAsync(s, null, null, false, ct));
        foreach (var e in teachers) list.Add(await BorrowerAsync(null, e, EmployeeType.Teacher, false, ct));
        foreach (var e in staff) list.Add(await BorrowerAsync(null, e, EmployeeType.Staff, false, ct));
        return list;
    }

    public async Task<BorrowerView> BorrowerViewAsync(Guid? studentId, Guid? employeeId, EmployeeType? type, CancellationToken ct)
    {
        access.EnsureManage();
        return await BorrowerAsync(studentId, employeeId, type, true, ct);
    }

    private async Task<BorrowerView> BorrowerAsync(Guid? studentId, Guid? employeeId, EmployeeType? type, bool withLoans, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        Borrowers.Who who;
        if (studentId is { } sid) who = (await borrowers.StudentsAsync([sid], ct)).GetValueOrDefault(sid) ?? throw new NotFoundException("Student");
        else if (employeeId is { } eid) who = (await borrowers.EmployeesAsync([eid], ct)).GetValueOrDefault(eid) ?? throw new NotFoundException("Employee");
        else throw new BusinessRuleException("Choose a student or a member of staff.");
        var today = await calendar.TodayAsync(ct);
        var mine = db.BookIssues.Where(i => studentId != null ? i.StudentId == studentId : i.EmployeeId == employeeId);
        var onLoan = await mine.CountAsync(i => OpenStatuses.Contains(i.Status), ct);
        var overdue = await mine.CountAsync(i => OpenStatuses.Contains(i.Status) && i.DueOn < today, ct);
        var fines = await FinesDueAsync(studentId, employeeId, ct);
        var limit = studentId is not null ? s.StudentMaxBooks : s.StaffMaxBooks;
        string? blocked = !who.Active ? "No longer at the school." : onLoan >= limit ? $"Already has {onLoan} of {limit} books." : s.BlockWhenOverdue && overdue > 0 ? "Has an overdue book. Take it back first." : null;
        var loans = withLoans ? await LoanViewsAsync(mine.Where(i => OpenStatuses.Contains(i.Status)).OrderBy(i => i.DueOn), ct) : [];
        return new BorrowerView(studentId is not null ? "student" : "staff", studentId, employeeId, studentId is null ? type : null, who.Name, who.Detail, who.Code, who.Photo,
            onLoan, limit, overdue, fines, blocked is null, blocked, loans);
    }

    private async Task<decimal> FinesDueAsync(Guid? studentId, Guid? employeeId, CancellationToken ct) =>
        await db.BookReturns.Where(r => r.FineAmount > 0 && !r.FinePaid && !r.FineWaived && r.FeeDemandId == null
                && (studentId != null ? r.BookIssue.StudentId == studentId : r.BookIssue.EmployeeId == employeeId))
            .SumAsync(r => (decimal?)r.FineAmount, ct) ?? 0;

    // ---------------- issue ----------------

    public async Task<LoanView> IssueAsync(IssueRequest req, CancellationToken ct)
    {
        access.EnsureManage();
        var s = await settings.GetAsync(ct);
        var acc = req.AccessionNumber.Trim().ToUpperInvariant();
        var copy = await db.LibraryBookCopies.Include(c => c.LibraryBook).FirstOrDefaultAsync(c => c.AccessionNumber == acc, ct)
                   ?? throw new BusinessRuleException($"No copy with accession number {acc}.");
        if (copy.LibraryBook.ReferenceOnly) throw new BusinessRuleException("This is a reference book. It is read in the library and not issued.");
        var borrower = await BorrowerAsync(req.StudentId, req.StudentId is null ? req.EmployeeId : null, req.EmployeeType, false, ct);
        if (!borrower.CanBorrow) throw new BusinessRuleException(borrower.Blocked!);
        var today = await calendar.TodayAsync(ct);

        LibraryReservation? mineHeld = null;
        if (copy.Status == CopyStatus.OnHold)
        {
            mineHeld = await db.LibraryReservations.FirstOrDefaultAsync(r => r.HeldCopyId == copy.Id && r.Status == ReservationStatus.Ready, ct);
            var forThem = mineHeld is not null && (req.StudentId != null ? mineHeld.StudentId == req.StudentId : mineHeld.EmployeeId == req.EmployeeId);
            if (!forThem) throw new BusinessRuleException("This copy is kept aside for someone who reserved it.");
        }
        else if (copy.Status != CopyStatus.Available)
            throw new BusinessRuleException(copy.Status == CopyStatus.Issued ? "This copy is already on loan. Take it back first." : $"This copy is marked {copy.Status.ToString().ToLowerInvariant()}.");

        // Free copies are kept for people waiting, first come first served.
        if (mineHeld is null)
        {
            var waiting = await db.LibraryReservations.Where(r => r.LibraryBookId == copy.LibraryBookId && r.Status == ReservationStatus.Waiting).OrderBy(r => r.CreatedAt).FirstOrDefaultAsync(ct);
            var free = await db.LibraryBookCopies.CountAsync(c => c.LibraryBookId == copy.LibraryBookId && c.Status == CopyStatus.Available, ct);
            var theirs = waiting is not null && (req.StudentId != null ? waiting.StudentId == req.StudentId : waiting.EmployeeId == req.EmployeeId);
            if (waiting is not null && !theirs && free <= 1) throw new BusinessRuleException("Someone has reserved this book and this is the last free copy.");
            if (theirs) mineHeld = waiting;
        }

        DateOnly due;
        if (req.DueOn is { } d)
        {
            if (d <= today || d > today.AddDays(180)) throw new BusinessRuleException("The due date must be after today and within 180 days.");
            due = d;
        }
        else
        {
            var days = req.StudentId is not null ? s.StudentLoanDays : s.StaffLoanDays;
            var cal = await calendar.RangeAsync(today, today.AddDays(days + 40), ct);
            due = LibraryMath.DueDate(today, days, x => !cal.IsWorkingDay(x));
        }

        Guid? userId = req.StudentId is { } sid ? (await borrowers.StudentsAsync([sid], ct))[sid].UserId : (await borrowers.EmployeesAsync([req.EmployeeId!.Value], ct))[req.EmployeeId!.Value].UserId;
        var issue = new BookIssue
        {
            LibraryBookId = copy.LibraryBookId, LibraryBookCopyId = copy.Id, StudentId = req.StudentId, EmployeeId = req.StudentId is null ? req.EmployeeId : null,
            EmployeeType = req.StudentId is null ? req.EmployeeType : null, BorrowerUserId = userId, IssuedOn = today, DueOn = due, IssuedBy = access.UserId
        };
        db.BookIssues.Add(issue);
        copy.Status = CopyStatus.Issued;
        if (mineHeld is not null) { mineHeld.Status = ReservationStatus.Fulfilled; mineHeld.ClosedAt = clock.UtcNow; mineHeld.HeldCopyId = null; }
        await db.SaveChangesAsync(ct);
        await CatalogService.RecountAsync(db, copy.LibraryBookId, ct);
        if (req.StudentId is { } student)
            await NotifyAsync(await notices.StudentAndParentUsersAsync([student], ct), new Notice("LIBRARY_ISSUED", "Library book borrowed", $"{borrower.Name} borrowed \"{copy.LibraryBook.Title}\". Please return it by {due:dd MMM}.",
                "पुस्तकालय से पुस्तक ली", $"{borrower.Name} ने \"{copy.LibraryBook.Title}\" ली। कृपया {due:dd MMM} तक लौटाएँ।", new { issueId = issue.Id }), ct);
        await db.SaveChangesAsync(ct);
        return (await LoanViewsAsync(db.BookIssues.Where(i => i.Id == issue.Id), ct))[0];
    }

    // ---------------- return ----------------

    private async Task<BookIssue> OpenLoanAsync(string accession, CancellationToken ct)
    {
        var acc = accession.Trim().ToUpperInvariant();
        return await db.BookIssues.Include(i => i.LibraryBook).Include(i => i.LibraryBookCopy)
                   .FirstOrDefaultAsync(i => i.LibraryBookCopy.AccessionNumber == acc && OpenStatuses.Contains(i.Status), ct)
               ?? throw new BusinessRuleException($"Copy {acc} isn't on loan.");
    }

    public async Task<ReturnPreview> PreviewReturnAsync(string accession, CancellationToken ct)
    {
        access.EnsureManage();
        var s = await settings.GetAsync(ct);
        var issue = await OpenLoanAsync(accession, ct);
        var today = await calendar.TodayAsync(ct);
        var late = LibraryMath.DaysLate(issue.DueOn, today, s.GraceDays);
        var next = await db.LibraryReservations.Where(r => r.LibraryBookId == issue.LibraryBookId && r.Status == ReservationStatus.Waiting).OrderBy(r => r.CreatedAt).FirstOrDefaultAsync(ct);
        string? nextName = next is null ? null : (await ReservationsForAsync(db, borrowers, db.LibraryReservations.Where(r => r.Id == next.Id), ct))[0].Borrower;
        return new ReturnPreview((await LoanViewsAsync(db.BookIssues.Where(i => i.Id == issue.Id), ct))[0], late, LibraryMath.LateFine(late, s.FinePerDay, s.MaxFinePerBook),
            issue.LibraryBook.Price, issue.StudentId is not null && s.FinesToFeeAccount, nextName);
    }

    public async Task<ReturnResult> ReturnAsync(ReturnRequest req, CancellationToken ct)
    {
        access.EnsureManage();
        var s = await settings.GetAsync(ct);
        var issue = await OpenLoanAsync(req.AccessionNumber, ct);
        var today = await calendar.TodayAsync(ct);
        var late = LibraryMath.DaysLate(issue.DueOn, today, s.GraceDays);
        var damage = Math.Max(0, req.DamageCharge ?? 0);
        if (damage > 100_000) throw new BusinessRuleException("The damage charge is too large.");
        var fine = LibraryMath.TotalCharge(LibraryMath.LateFine(late, s.FinePerDay, s.MaxFinePerBook), req.Lost, issue.LibraryBook.Price, damage);
        var note = string.IsNullOrWhiteSpace(req.Note) ? null : req.Note.Trim();
        var ret = new BookReturn
        {
            BookIssueId = issue.Id, ReturnedOn = today, DaysLate = late, FineAmount = fine, Lost = req.Lost, ReceivedBy = access.UserId,
            Condition = string.IsNullOrWhiteSpace(req.Condition) ? null : req.Condition.Trim()
        };
        db.BookReturns.Add(ret);
        issue.Status = req.Lost ? BookIssueStatus.Lost : BookIssueStatus.Returned;
        issue.LibraryBookCopy.Status = req.Lost ? CopyStatus.Lost : damage > 0 ? CopyStatus.Damaged : CopyStatus.Available;
        if (damage > 0 || req.Lost) issue.LibraryBookCopy.Notes = req.Lost ? $"Lost by borrower, reported {today:dd MMM yyyy}" : ret.Condition ?? "Returned damaged";
        await SettleAsync(ret, issue, fine > 0 ? req.Fine : "none", note, ct);
        await db.SaveChangesAsync(ct);
        await CatalogService.RecountAsync(db, issue.LibraryBookId, ct);
        var held = await PromoteAsync(issue.LibraryBookId, ct);
        await db.SaveChangesAsync(ct);
        var view = (await LoanViewsAsync(db.BookIssues.Where(i => i.Id == issue.Id), ct))[0];
        return new ReturnResult(view, fine, view.FineStatus ?? "none", held);
    }

    /// <summary>How a fine is settled: added to the student's fee account, collected at the library, or waived.</summary>
    private async Task SettleAsync(BookReturn ret, BookIssue issue, string action, string? note, CancellationToken ct)
    {
        if (ret.FineAmount == 0 || action == "none") return;
        var s = await settings.GetAsync(ct);
        switch (action)
        {
            case "account":
                if (issue.StudentId is not { } sid) throw new BusinessRuleException("Only a student's fine can go to the fee account.");
                if (!s.FinesToFeeAccount) throw new BusinessRuleException("Library fines aren't added to fee accounts in this school (Library settings).");
                var head = await fees.HeadAsync(ModuleFeeLink.LibraryFineCode, "Library fine", ct);
                var today = await calendar.TodayAsync(ct);
                var title = issue.LibraryBook?.Title ?? await db.LibraryBooks.Where(b => b.Id == issue.LibraryBookId).Select(b => b.Title).FirstAsync(ct);
                var what = ret.Lost ? $"Lost book: {title}" : ret.DaysLate > 0 ? $"{title}, {ret.DaysLate} day(s) late" : $"{title} (damage)";
                var demand = await fees.ChargeAsync(sid, head, ret.FineAmount, today.AddDays(7), what, "LIBRARY_FINE_CHARGED", ct);
                ret.FeeDemandId = demand.Id;
                ret.FineNote = note ?? "Added to the fee account";
                await NotifyAsync(await notices.StudentAndParentUsersAsync([sid], ct), new Notice("LIBRARY_FINE", "Library fine added", $"₹{ret.FineAmount:#,##0.##} for \"{title}\" has been added to the fee account.",
                    "पुस्तकालय जुर्माना", $"\"{title}\" के लिए ₹{ret.FineAmount:#,##0.##} शुल्क खाते में जोड़ा गया।", new { returnId = ret.Id }), ct);
                break;
            case "paid":
                ret.FinePaid = true;
                ret.FineNote = note ?? "Paid at the library";
                break;
            case "waive":
                if (note is null) throw new BusinessRuleException("Say why the fine is waived.");
                ret.FineWaived = true;
                ret.FineNote = note;
                break;
            case "later":
                ret.FineNote = note;
                break;
            default: throw new BusinessRuleException("Choose how the fine is settled: fee account, paid, waive or later.");
        }
    }

    public async Task<FineRow> SettleFineAsync(Guid returnId, SettleFineRequest req, CancellationToken ct)
    {
        access.EnsureManage();
        var ret = await db.BookReturns.Include(r => r.BookIssue).ThenInclude(i => i.LibraryBook).FirstOrDefaultAsync(r => r.Id == returnId, ct) ?? throw new NotFoundException("Fine");
        if (ret.FineAmount == 0) throw new BusinessRuleException("There is no fine on this return.");
        if (ret.FinePaid || ret.FineWaived) throw new BusinessRuleException("This fine is already settled.");
        var note = string.IsNullOrWhiteSpace(req.Note) ? null : req.Note.Trim();
        if (ret.FeeDemandId is { } demand)
        {
            // On the fee account: only a waiver is possible here, and only while it is unpaid there.
            if (req.Action != "waive") throw new BusinessRuleException("This fine is on the fee account; it is paid at the fee counter or online.");
            if (note is null) throw new BusinessRuleException("Say why the fine is waived.");
            if (!await fees.CancelChargeAsync(demand, $"Library fine waived: {note}", ct)) throw new BusinessRuleException("This fine has been paid on the fee account. A refund is handled by the fee office.");
            ret.FineWaived = true; ret.FineNote = note;
        }
        else await SettleAsync(ret, ret.BookIssue, req.Action, note, ct);
        await db.SaveChangesAsync(ct);
        return (await FineRowsAsync(db.BookReturns.Where(r => r.Id == returnId), ct))[0];
    }

    public async Task<IReadOnlyList<FineRow>> FinesAsync(bool outstandingOnly, CancellationToken ct)
    {
        access.EnsureManage();
        var q = db.BookReturns.Where(r => r.FineAmount > 0);
        if (outstandingOnly) q = q.Where(r => !r.FinePaid && !r.FineWaived && r.FeeDemandId == null);
        return await FineRowsAsync(q.OrderByDescending(r => r.ReturnedOn).Take(500), ct);
    }

    private async Task<List<FineRow>> FineRowsAsync(IQueryable<BookReturn> q, CancellationToken ct)
    {
        var rows = await q.AsNoTracking().Select(r => new
        {
            r.Id, r.BookIssueId, r.BookIssue.StudentId, r.BookIssue.EmployeeId, r.BookIssue.LibraryBook.Title, r.ReturnedOn, r.DaysLate, r.Lost, r.FineAmount, r.FinePaid, r.FineWaived, r.FineNote,
            Demand = db.FeeDemands.Where(d => d.Id == r.FeeDemandId).Select(d => new { d.Status, d.PaidAmount }).FirstOrDefault()
        }).ToListAsync(ct);
        var students = await borrowers.StudentsAsync(rows.Where(r => r.StudentId != null).Select(r => r.StudentId!.Value), ct);
        var employees = await borrowers.EmployeesAsync(rows.Where(r => r.EmployeeId != null).Select(r => r.EmployeeId!.Value), ct);
        return rows.Select(r =>
        {
            var who = r.StudentId is { } s && students.TryGetValue(s, out var st) ? st : r.EmployeeId is { } e && employees.TryGetValue(e, out var em) ? em : null;
            var status = r.FineWaived ? "waived" : r.FinePaid ? "paid" : r.Demand is { } d ? (d.Status == DemandStatus.Paid ? "paid on fee account" : d.Status == DemandStatus.Cancelled ? "waived" : "on fee account") : "due";
            return new FineRow(r.Id, r.BookIssueId, who?.Name ?? "—", who?.Detail, r.Title, r.ReturnedOn, r.DaysLate, r.Lost, r.FineAmount, status, r.FineNote, r.StudentId);
        }).ToList();
    }

    // ---------------- renew ----------------

    /// <summary>Extends a loan by the normal loan period from today. The desk, or the borrower (a parent for their child) themselves.</summary>
    public async Task<LoanView> RenewAsync(Guid issueId, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        var issue = await db.BookIssues.FirstOrDefaultAsync(i => i.Id == issueId && OpenStatuses.Contains(i.Status), ct) ?? throw new NotFoundException("Loan");
        if (!access.CanManage && !await IsMineAsync(issue.StudentId, issue.EmployeeId, ct)) throw new NotFoundException("Loan");
        var today = await calendar.TodayAsync(ct);
        if (issue.DueOn < today) throw new BusinessRuleException("This book is overdue. Return it to the library.");
        if (issue.Renewals >= s.MaxRenewals) throw new BusinessRuleException(s.MaxRenewals == 0 ? "Loans can't be renewed in this library." : $"Already renewed {issue.Renewals} time(s), the most allowed.");
        if (await db.LibraryReservations.AnyAsync(r => r.LibraryBookId == issue.LibraryBookId && r.Status == ReservationStatus.Waiting, ct))
            throw new BusinessRuleException("Someone is waiting for this book, so it can't be renewed.");
        var days = issue.StudentId is not null ? s.StudentLoanDays : s.StaffLoanDays;
        var cal = await calendar.RangeAsync(today, today.AddDays(days + 40), ct);
        issue.DueOn = LibraryMath.DueDate(today, days, x => !cal.IsWorkingDay(x));
        issue.Renewals++;
        issue.Status = BookIssueStatus.Issued;
        await db.SaveChangesAsync(ct);
        return (await LoanViewsAsync(db.BookIssues.Where(i => i.Id == issueId), ct))[0];
    }

    private async Task<bool> IsMineAsync(Guid? studentId, Guid? employeeId, CancellationToken ct)
    {
        if (studentId is { } sid) return await access.CanSeeStudentAsync(sid, ct) && !await IsTeacherOnlyAsync(sid, ct);
        var me = await borrowers.SelfAsync(access.UserId, ct);
        return employeeId is not null && me.EmployeeId == employeeId;
    }

    /// <summary>A teacher sees students they teach but can't act on their loans; only the student and their parents can.</summary>
    private async Task<bool> IsTeacherOnlyAsync(Guid studentId, CancellationToken ct)
    {
        var uid = access.UserId;
        var own = await db.Students.AnyAsync(s => s.Id == studentId && s.UserId == uid, ct);
        var parent = await db.ParentStudentMappings.AnyAsync(m => m.StudentId == studentId && m.Parent.UserId == uid, ct);
        return !own && !parent;
    }

    // ---------------- loans list ----------------

    public async Task<PagedResult<LoanView>> LoansAsync(LoanQuery q, CancellationToken ct)
    {
        access.EnsureManage();
        var today = await calendar.TodayAsync(ct);
        var query = db.BookIssues.AsQueryable();
        query = q.Status switch
        {
            "overdue" => query.Where(i => OpenStatuses.Contains(i.Status) && i.DueOn < today),
            "returned" => query.Where(i => !OpenStatuses.Contains(i.Status)),
            "all" => query,
            _ => query.Where(i => OpenStatuses.Contains(i.Status)),
        };
        if (q.StudentId is { } sid) query = query.Where(i => i.StudentId == sid);
        if (q.From is { } f) query = query.Where(i => i.IssuedOn >= f);
        if (q.To is { } t) query = query.Where(i => i.IssuedOn <= t);
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var term = q.Search.Trim().ToLower();
            query = query.Where(i => i.LibraryBook.Title.ToLower().Contains(term) || i.LibraryBookCopy.AccessionNumber.ToLower() == term
                || db.Students.Any(s => s.Id == i.StudentId && ((s.FirstName + " " + (s.LastName ?? "")).ToLower().Contains(term) || s.AdmissionNumber.ToLower() == term))
                || db.Teachers.Any(e => e.Id == i.EmployeeId && e.FullName.ToLower().Contains(term))
                || db.Staff.Any(e => e.Id == i.EmployeeId && e.FullName.ToLower().Contains(term)));
        }
        var total = await query.CountAsync(ct);
        var pageSize = Math.Clamp(q.PageSize, 1, 200);
        var ordered = q.Status is "returned" or "all" ? query.OrderByDescending(i => i.IssuedOn).ThenByDescending(i => i.CreatedAt) : query.OrderBy(i => i.DueOn);
        var rows = await LoanViewsAsync(ordered.Skip((Math.Max(q.Page, 1) - 1) * pageSize).Take(pageSize), ct);
        return new PagedResult<LoanView>(rows, Math.Max(q.Page, 1), pageSize, total);
    }

    public async Task<(byte[] Content, string FileName)> LoansExcelAsync(LoanQuery q, CancellationToken ct)
    {
        var page = await LoansAsync(q with { Page = 1, PageSize = 200 }, ct);
        var rows = new List<LoanView>(page.Items);
        for (var p = 2; p <= Math.Min(page.TotalPages, 50); p++) rows.AddRange((await LoansAsync(q with { Page = p, PageSize = 200 }, ct)).Items);
        return (sheets.Write([new Sheet("Loans", ["Accession", "Title", "Author", "Borrower", "Class / role", "Issued", "Due", "Days overdue", "Renewals", "Status", "Returned", "Fine", "Fine status"],
            rows.Select(l => (IReadOnlyList<object?>)[l.AccessionNumber, l.Title, l.Author, l.Borrower, l.BorrowerDetail, l.IssuedOn.ToString("yyyy-MM-dd"), l.DueOn.ToString("yyyy-MM-dd"),
                l.DaysOverdue, l.Renewals, l.Status.ToString(), l.ReturnedOn?.ToString("yyyy-MM-dd"), l.Fine, l.FineStatus]).ToList())]),
            $"library-{q.Status ?? "open"}-{await calendar.TodayAsync(ct):yyyyMMdd}.xlsx");
    }

    // ---------------- reservations ----------------

    public async Task<ReservationView> ReserveAsync(ReserveRequest req, CancellationToken ct)
    {
        Guid? studentId = req.StudentId, employeeId = req.StudentId is null ? req.EmployeeId : null;
        EmployeeType? type = req.StudentId is null ? req.EmployeeType : null;
        if (!access.CanManage)
        {
            access.EnsureRead();
            if (studentId is null)
            {
                var me = await borrowers.SelfAsync(access.UserId, ct);
                if (me.EmployeeId is null && me.StudentId is null) throw new ForbiddenException();
                if (me.EmployeeId is not null) { studentId = null; employeeId = me.EmployeeId; type = me.Type; } else { studentId = me.StudentId; employeeId = null; type = null; }
            }
            else if (!await IsMineAsync(studentId, null, ct)) throw new ForbiddenException();
        }
        if (studentId is null && employeeId is null) throw new BusinessRuleException("Choose who the reservation is for.");
        var book = await db.LibraryBooks.FirstOrDefaultAsync(b => b.Id == req.BookId, ct) ?? throw new NotFoundException("Book");
        if (book.ReferenceOnly) throw new BusinessRuleException("Reference books can't be reserved; read them in the library.");
        if (book.TotalCopies == 0) throw new BusinessRuleException("The library has no copies of this book.");
        if (await db.LibraryReservations.AnyAsync(r => r.LibraryBookId == book.Id && (r.Status == ReservationStatus.Waiting || r.Status == ReservationStatus.Ready)
                && (studentId != null ? r.StudentId == studentId : r.EmployeeId == employeeId), ct))
            throw new BusinessRuleException("Already reserved.");
        if (await db.BookIssues.AnyAsync(i => i.LibraryBookId == book.Id && OpenStatuses.Contains(i.Status) && (studentId != null ? i.StudentId == studentId : i.EmployeeId == employeeId), ct))
            throw new BusinessRuleException("This book is already on loan to them.");
        var waitingCount = await db.LibraryReservations.CountAsync(r => r.LibraryBookId == book.Id && r.Status == ReservationStatus.Waiting, ct);
        if (book.AvailableCopies > waitingCount && access.CanManage == false)
            throw new BusinessRuleException("A copy is on the shelf now. Ask at the library desk.");
        Guid? userId = studentId is { } sid ? (await borrowers.StudentsAsync([sid], ct)).GetValueOrDefault(sid)?.UserId : (await borrowers.EmployeesAsync([employeeId!.Value], ct)).GetValueOrDefault(employeeId!.Value)?.UserId;
        var r = new LibraryReservation { LibraryBookId = book.Id, StudentId = studentId, EmployeeId = employeeId, EmployeeType = type, BorrowerUserId = userId };
        db.LibraryReservations.Add(r);
        await db.SaveChangesAsync(ct);
        await PromoteAsync(book.Id, ct);
        await db.SaveChangesAsync(ct);
        return (await ReservationsForAsync(db, borrowers, db.LibraryReservations.Where(x => x.Id == r.Id), ct))[0];
    }

    public async Task CancelReservationAsync(Guid id, CancellationToken ct)
    {
        var r = await db.LibraryReservations.FirstOrDefaultAsync(x => x.Id == id && (x.Status == ReservationStatus.Waiting || x.Status == ReservationStatus.Ready), ct) ?? throw new NotFoundException("Reservation");
        if (!access.CanManage && !await IsMineAsync(r.StudentId, r.EmployeeId, ct)) throw new NotFoundException("Reservation");
        await ReleaseAsync(r, ReservationStatus.Cancelled, ct);
        await db.SaveChangesAsync(ct);
        await PromoteAsync(r.LibraryBookId, ct);
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<ReservationView>> ReservationsAsync(CancellationToken ct)
    {
        access.EnsureManage();
        return await ReservationsForAsync(db, borrowers, db.LibraryReservations.Where(r => r.Status == ReservationStatus.Waiting || r.Status == ReservationStatus.Ready), ct);
    }

    private async Task ReleaseAsync(LibraryReservation r, ReservationStatus to, CancellationToken ct)
    {
        if (r.HeldCopyId is { } copyId && await db.LibraryBookCopies.FirstOrDefaultAsync(c => c.Id == copyId, ct) is { Status: CopyStatus.OnHold } copy)
            copy.Status = CopyStatus.Available;
        r.Status = to; r.HeldCopyId = null; r.ClosedAt = clock.UtcNow;
        await db.SaveChangesAsync(ct);
        await CatalogService.RecountAsync(db, r.LibraryBookId, ct);
    }

    /// <summary>Puts free copies aside for people waiting (oldest first) and tells them. Returns who the last held copy is for.</summary>
    public async Task<string?> PromoteAsync(Guid bookId, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        string? last = null;
        var waiting = await db.LibraryReservations.Where(r => r.LibraryBookId == bookId && r.Status == ReservationStatus.Waiting).OrderBy(r => r.CreatedAt).ToListAsync(ct);
        if (waiting.Count == 0) return null;
        var free = await db.LibraryBookCopies.Where(c => c.LibraryBookId == bookId && c.Status == CopyStatus.Available).OrderBy(c => c.AccessionNumber).ToListAsync(ct);
        var today = await calendar.TodayAsync(ct);
        var title = await db.LibraryBooks.Where(b => b.Id == bookId).Select(b => b.Title).FirstAsync(ct);
        foreach (var (r, copy) in waiting.Zip(free))
        {
            copy.Status = CopyStatus.OnHold;
            r.Status = ReservationStatus.Ready; r.HeldCopyId = copy.Id; r.ReadyUntil = today.AddDays(s.HoldDays);
            var users = r.StudentId is { } sid ? await notices.StudentAndParentUsersAsync([sid], ct) : r.BorrowerUserId is { } u ? [u] : [];
            await NotifyAsync(users, new Notice("LIBRARY_RESERVATION_READY", "Reserved book is ready", $"\"{title}\" is kept for you at the library until {r.ReadyUntil:dd MMM}.",
                "आरक्षित पुस्तक तैयार", $"\"{title}\" पुस्तकालय में {r.ReadyUntil:dd MMM} तक आपके लिए रखी है।", new { reservationId = r.Id }), ct);
            last = (await ReservationsForAsync(db, borrowers, db.LibraryReservations.Where(x => x.Id == r.Id), ct)).FirstOrDefault()?.Borrower;
        }
        await db.SaveChangesAsync(ct);
        await CatalogService.RecountAsync(db, bookId, ct);
        return last;
    }

    // ---------------- summary ----------------

    public async Task<LibrarySummary> SummaryAsync(CancellationToken ct)
    {
        access.EnsureManage();
        var today = await calendar.TodayAsync(ct);
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var titles = await db.LibraryBooks.CountAsync(ct);
        var copies = await db.LibraryBooks.SumAsync(b => (int?)b.TotalCopies, ct) ?? 0;
        var open = db.BookIssues.Where(i => OpenStatuses.Contains(i.Status));
        var since = today.AddDays(-180);
        var top = await db.BookIssues.Where(i => i.IssuedOn >= since).GroupBy(i => i.LibraryBookId).Select(g => new { Id = g.Key, Loans = g.Count() })
            .OrderByDescending(g => g.Loans).Take(8).ToListAsync(ct);
        var topIds = top.Select(t => t.Id).ToList();
        var names = await db.LibraryBooks.AsNoTracking().Where(b => topIds.Contains(b.Id)).ToDictionaryAsync(b => b.Id, b => new { b.Title, b.Author }, ct);
        var popular = top.Where(t => names.ContainsKey(t.Id)).Select(t => new PopularBook(t.Id, names[t.Id].Title, names[t.Id].Author, t.Loans)).ToList();
        return new LibrarySummary(titles, copies, await open.CountAsync(ct), await open.CountAsync(i => i.DueOn < today, ct),
            await db.BookIssues.CountAsync(i => i.IssuedOn == today, ct), await db.BookReturns.CountAsync(r => r.ReturnedOn == today, ct),
            await db.LibraryReservations.CountAsync(r => r.Status == ReservationStatus.Waiting, ct), await db.LibraryReservations.CountAsync(r => r.Status == ReservationStatus.Ready, ct),
            await db.BookReturns.Where(r => r.FineAmount > 0 && !r.FinePaid && !r.FineWaived && r.FeeDemandId == null).SumAsync(r => (decimal?)r.FineAmount, ct) ?? 0,
            await db.BookReturns.Where(r => r.FinePaid && r.ReturnedOn >= monthStart).SumAsync(r => (decimal?)r.FineAmount, ct) ?? 0,
            popular, await LoanViewsAsync(open.Where(i => i.DueOn == today).OrderBy(i => i.LibraryBook.Title).Take(30), ct));
    }

    // ---------------- self service ----------------

    /// <summary>A student's own loans, a parent's child's (studentId), or a member of staff's own.</summary>
    public async Task<MyLibrary> MineAsync(Guid? studentId, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        Guid? sid = null, eid = null;
        string name;
        if (studentId is { } given)
        {
            if (!await access.CanSeeStudentAsync(given, ct) || await IsTeacherOnlyAsync(given, ct)) throw new ForbiddenException();
            sid = given;
        }
        else
        {
            var me = await borrowers.SelfAsync(access.UserId, ct);
            if (me.EmployeeId is not null) eid = me.EmployeeId; else sid = me.StudentId;
            if (sid is null && eid is null) throw new BusinessRuleException("Choose a child.");
        }
        if (sid is { } x) name = (await borrowers.StudentsAsync([x], ct)).GetValueOrDefault(x)?.Name ?? "—";
        else name = (await borrowers.EmployeesAsync([eid!.Value], ct)).GetValueOrDefault(eid!.Value)?.Name ?? "—";
        var mine = db.BookIssues.Where(i => sid != null ? i.StudentId == sid : i.EmployeeId == eid);
        var current = await LoanViewsAsync(mine.Where(i => OpenStatuses.Contains(i.Status)).OrderBy(i => i.DueOn), ct);
        var history = await LoanViewsAsync(mine.Where(i => !OpenStatuses.Contains(i.Status)).OrderByDescending(i => i.IssuedOn).Take(30), ct);
        var reservations = await ReservationsForAsync(db, borrowers, db.LibraryReservations.Where(r => (sid != null ? r.StudentId == sid : r.EmployeeId == eid)
            && (r.Status == ReservationStatus.Waiting || r.Status == ReservationStatus.Ready)), ct);
        var fines = await FineRowsAsync(db.BookReturns.Where(r => r.FineAmount > 0 && (sid != null ? r.BookIssue.StudentId == sid : r.BookIssue.EmployeeId == eid)).OrderByDescending(r => r.ReturnedOn).Take(20), ct);
        return new MyLibrary(name, sid is not null ? s.StudentMaxBooks : s.StaffMaxBooks, sid is not null ? s.StudentLoanDays : s.StaffLoanDays, current, history, reservations,
            fines.Where(f => f.Status == "due").Sum(f => f.Amount), fines);
    }

    /// <summary>Books a student still has (blocks a TC when the school requires library clearance).</summary>
    public async Task EnsureClearedForTcAsync(Guid studentId, CancellationToken ct)
    {
        if (!(await settings.GetAsync(ct)).RequireClearanceForTc) return;
        var open = await db.BookIssues.CountAsync(i => i.StudentId == studentId && OpenStatuses.Contains(i.Status), ct);
        if (open > 0) throw new BusinessRuleException($"{open} library book(s) haven't been returned. Take them back (or record them as lost) before issuing a transfer certificate.");
        var fines = await FinesDueAsync(studentId, null, ct);
        if (fines > 0) throw new BusinessRuleException($"Library fines of ₹{fines:#,##0.##} are unpaid. Settle them at the library before issuing a transfer certificate.");
    }

    // ---------------- reminders (daily job) ----------------

    /// <summary>
    /// Daily: due-tomorrow reminders, overdue notices on days 1, 3 and 7 and then weekly, loans marked overdue, and holds that
    /// weren't collected released to the next person. Returns the number of notices queued.
    /// </summary>
    public async Task<int> DailyAsync(CancellationToken ct)
    {
        var today = await calendar.TodayAsync(ct);
        var count = 0;
        foreach (var i in await db.BookIssues.Where(i => i.Status == BookIssueStatus.Issued && i.DueOn < today).ToListAsync(ct)) i.Status = BookIssueStatus.Overdue;
        await db.SaveChangesAsync(ct);

        var due = await db.BookIssues.AsNoTracking().Where(i => OpenStatuses.Contains(i.Status) && i.DueOn <= today.AddDays(1))
            .Select(i => new { i.Id, i.StudentId, i.BorrowerUserId, i.DueOn, i.LibraryBook.Title }).ToListAsync(ct);
        foreach (var i in due)
        {
            var late = today.DayNumber - i.DueOn.DayNumber;
            Notice? n = late == -1
                ? new Notice("LIBRARY_DUE", "Library book due tomorrow", $"Please return \"{i.Title}\" tomorrow ({i.DueOn:dd MMM}).", "पुस्तक कल लौटानी है",
                    $"कृपया \"{i.Title}\" कल ({i.DueOn:dd MMM}) लौटाएँ।", new { issueId = i.Id, kind = "due" })
                : late is 1 or 3 or 7 || (late > 7 && late % 7 == 0)
                    ? new Notice("LIBRARY_OVERDUE", "Library book overdue", $"\"{i.Title}\" was due on {i.DueOn:dd MMM} ({late} days ago). Please return it; a fine applies.",
                        "पुस्तक की तारीख निकल गई", $"\"{i.Title}\" {i.DueOn:dd MMM} को लौटानी थी ({late} दिन पहले)। कृपया लौटाएँ; जुर्माना लगेगा।", new { issueId = i.Id, kind = "overdue", late })
                    : null;
            if (n is null) continue;
            var users = i.StudentId is { } sid ? await notices.StudentAndParentUsersAsync([sid], ct) : i.BorrowerUserId is { } u ? [u] : [];
            count += await notices.AddAsync(users, n, NoticeOptions.Default, ct);
        }
        foreach (var r in await db.LibraryReservations.Where(r => r.Status == ReservationStatus.Ready && r.ReadyUntil < today).ToListAsync(ct))
        {
            await ReleaseAsync(r, ReservationStatus.Expired, ct);
            await PromoteAsync(r.LibraryBookId, ct);
        }
        await db.SaveChangesAsync(ct);
        return count;
    }

    /// <summary>Sends an overdue notice now to everyone with an overdue book (once a day each).</summary>
    public async Task<int> RemindOverdueAsync(CancellationToken ct)
    {
        access.EnsureManage();
        var today = await calendar.TodayAsync(ct);
        var rows = await db.BookIssues.AsNoTracking().Where(i => OpenStatuses.Contains(i.Status) && i.DueOn < today)
            .Select(i => new { i.Id, i.StudentId, i.BorrowerUserId, i.DueOn, i.LibraryBook.Title }).ToListAsync(ct);
        var count = 0;
        foreach (var i in rows)
        {
            var users = i.StudentId is { } sid ? await notices.StudentAndParentUsersAsync([sid], ct) : i.BorrowerUserId is { } u ? [u] : [];
            count += await notices.AddAsync(users, new Notice("LIBRARY_OVERDUE", "Library book overdue", $"\"{i.Title}\" was due on {i.DueOn:dd MMM}. Please return it to the library.",
                "पुस्तक की तारीख निकल गई", $"\"{i.Title}\" {i.DueOn:dd MMM} को लौटानी थी। कृपया पुस्तकालय में लौटाएँ।", new { issueId = i.Id, kind = "reminder", day = today.DayNumber }), NoticeOptions.Default, ct);
        }
        await db.SaveChangesAsync(ct);
        return rows.Count;
    }

    private async Task NotifyAsync(IEnumerable<Guid> users, Notice n, CancellationToken ct) => await notices.AddAsync(users, n, NoticeOptions.Default, ct);
}
