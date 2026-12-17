using FluentValidation;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Library;

/// <summary>
/// Loan rules. FinesToFeeAccount: a student's fine is added to their fee account (paid at the fee counter or online);
/// otherwise the librarian records it as paid or waived. Staff fines are always settled at the library.
/// </summary>
public sealed record LibrarySettings(int StudentLoanDays, int StaffLoanDays, int StudentMaxBooks, int StaffMaxBooks, int MaxRenewals, decimal FinePerDay,
    int GraceDays, decimal MaxFinePerBook, bool FinesToFeeAccount, int HoldDays, bool RequireClearanceForTc, string AccessionPrefix, bool BlockWhenOverdue)
{
    public static LibrarySettings Default => new(14, 30, 2, 5, 1, 2, 0, 100, true, 3, true, "ACC", true);
}

public sealed class LibrarySettingsValidator : AbstractValidator<LibrarySettings>
{
    public LibrarySettingsValidator()
    {
        RuleFor(x => x.StudentLoanDays).InclusiveBetween(1, 90);
        RuleFor(x => x.StaffLoanDays).InclusiveBetween(1, 180);
        RuleFor(x => x.StudentMaxBooks).InclusiveBetween(1, 20);
        RuleFor(x => x.StaffMaxBooks).InclusiveBetween(1, 50);
        RuleFor(x => x.MaxRenewals).InclusiveBetween(0, 5);
        RuleFor(x => x.FinePerDay).InclusiveBetween(0, 1000);
        RuleFor(x => x.GraceDays).InclusiveBetween(0, 30);
        RuleFor(x => x.MaxFinePerBook).InclusiveBetween(0, 100_000);
        RuleFor(x => x.HoldDays).InclusiveBetween(1, 14);
        RuleFor(x => x.AccessionPrefix).NotEmpty().MaximumLength(8).Matches("^[A-Za-z0-9/-]+$").WithMessage("Letters, digits, / or - only.");
    }
}

// ---------------- Catalogue ----------------

public sealed record SaveBookRequest(string? Isbn, string Title, string Author, string? Publisher, string? Category, string? Edition, string? ShelfLocation,
    string? Language, int? PublishedYear, decimal? Price, bool ReferenceOnly, int? Copies, IReadOnlyList<string>? AccessionNumbers);

public sealed class SaveBookValidator : AbstractValidator<SaveBookRequest>
{
    public SaveBookValidator()
    {
        RuleFor(x => x.Title).NotEmpty().MaximumLength(300);
        RuleFor(x => x.Author).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Isbn).Must(i => LibraryMath.IsValidIsbn(i!)).When(x => !string.IsNullOrWhiteSpace(x.Isbn)).WithMessage("That ISBN isn't valid (check the digits).");
        RuleFor(x => x.Category).MaximumLength(80);
        RuleFor(x => x.PublishedYear).InclusiveBetween(1500, 2100).When(x => x.PublishedYear is not null);
        RuleFor(x => x.Price).InclusiveBetween(0, 1_000_000).When(x => x.Price is not null);
        RuleFor(x => x.Copies).InclusiveBetween(0, 200).When(x => x.Copies is not null);
        RuleFor(x => x.AccessionNumbers!.Count).LessThanOrEqualTo(200).When(x => x.AccessionNumbers is not null);
    }
}

public sealed record AddCopiesRequest(int Count, IReadOnlyList<string>? AccessionNumbers, DateOnly? AcquiredOn);
public sealed record CopyStatusRequest(CopyStatus Status, string? Notes);

public sealed record BookListItem(Guid Id, string Title, string Author, string? Isbn, string? Category, string? ShelfLocation, string? Language, int TotalCopies,
    int AvailableCopies, int OnLoan, int Waiting, bool ReferenceOnly);

public sealed record CopyView(Guid Id, string AccessionNumber, CopyStatus Status, DateOnly? AcquiredOn, string? Notes, Guid? LoanId, string? Borrower, DateOnly? DueOn, string? HeldFor);

public sealed record BookDetail(Guid Id, string? Isbn, string Title, string Author, string? Publisher, string? Category, string? Edition, string? ShelfLocation,
    string? Language, int? PublishedYear, decimal? Price, bool ReferenceOnly, int TotalCopies, int AvailableCopies, IReadOnlyList<CopyView> Copies,
    IReadOnlyList<LoanView> RecentLoans, IReadOnlyList<ReservationView> Reservations, int TimesBorrowed);

public sealed record CatalogueFacets(IReadOnlyList<string> Categories, IReadOnlyList<string> Languages);
public sealed record ImportBooksResult(int Created, int CopiesAdded, IReadOnlyList<string> Errors);

// ---------------- Borrowers & circulation ----------------

/// <summary>Kind: student | staff. Detail: class and section, or designation.</summary>
public sealed record BorrowerView(string Kind, Guid? StudentId, Guid? EmployeeId, EmployeeType? EmployeeType, string Name, string? Detail, string? Code,
    string? PhotoFileId, int OnLoan, int Limit, int Overdue, decimal FinesDue, bool CanBorrow, string? Blocked, IReadOnlyList<LoanView> Loans);

public sealed record IssueRequest(string AccessionNumber, Guid? StudentId, Guid? EmployeeId, EmployeeType? EmployeeType, DateOnly? DueOn);

/// <summary>Fine: "account" (student's fee account), "paid" (collected at the library), "waive" (with a note).</summary>
public sealed record ReturnRequest(string AccessionNumber, bool Lost, string? Condition, decimal? DamageCharge, string Fine, string? Note);

public sealed record ReturnPreview(LoanView Loan, int DaysLate, decimal LateFine, decimal? ReplacementCost, bool CanChargeAccount, string? NextReservation);

public sealed record ReturnResult(LoanView Loan, decimal Fine, string FineStatus, string? HoldFor);

public sealed record LoanView(Guid Id, Guid BookId, string Title, string Author, string AccessionNumber, string Borrower, string? BorrowerDetail,
    Guid? StudentId, Guid? EmployeeId, DateOnly IssuedOn, DateOnly DueOn, int DaysOverdue, int Renewals, BookIssueStatus Status, DateOnly? ReturnedOn,
    decimal Fine, string? FineStatus, bool CanRenew);

public sealed record LoanQuery
{
    public string? Status { get; init; }          // open | overdue | returned | all
    public string? Search { get; init; }
    public Guid? StudentId { get; init; }
    public DateOnly? From { get; init; }
    public DateOnly? To { get; init; }
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 50;
}

public sealed record SettleFineRequest(string Action, string? Note);   // paid | waive | account

public sealed record FineRow(Guid ReturnId, Guid LoanId, string Borrower, string? BorrowerDetail, string Title, DateOnly ReturnedOn, int DaysLate, bool Lost,
    decimal Amount, string Status, string? Note, Guid? StudentId);

// ---------------- Reservations ----------------

public sealed record ReserveRequest(Guid BookId, Guid? StudentId, Guid? EmployeeId, EmployeeType? EmployeeType);

public sealed record ReservationView(Guid Id, Guid BookId, string Title, string Borrower, string? BorrowerDetail, ReservationStatus Status, DateTime CreatedAt,
    int Position, string? HeldCopy, DateOnly? ReadyUntil);

// ---------------- Reports & self service ----------------

public sealed record LibrarySummary(int Titles, int Copies, int OnLoan, int Overdue, int IssuedToday, int ReturnedToday, int Waiting, int ReadyForPickup,
    decimal FinesDue, decimal FinesCollectedThisMonth, IReadOnlyList<PopularBook> Popular, IReadOnlyList<LoanView> DueToday);

public sealed record PopularBook(Guid BookId, string Title, string Author, int Loans);

public sealed record MyLibrary(string Borrower, int Limit, int LoanDays, IReadOnlyList<LoanView> Current, IReadOnlyList<LoanView> History,
    IReadOnlyList<ReservationView> Reservations, decimal FinesDue, IReadOnlyList<FineRow> Fines);
