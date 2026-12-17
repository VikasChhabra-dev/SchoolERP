using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Application.People;
using SchoolERP.Domain.Authorization;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Attendance;

internal sealed record EmployeeRef(Guid Id, EmployeeType Type, string Code, string FullName, string? Designation, Guid? UserId,
    DateOnly JoiningDate, DateOnly? RelievingDate, bool IsActive);

internal static class EmployeeDirectory
{
    public static async Task<List<EmployeeRef>> AllAsync(IAppDbContext db, bool activeOnly, CancellationToken ct)
    {
        var teachers = await db.Teachers.AsNoTracking().Where(t => !activeOnly || t.IsActive)
            .Select(t => new EmployeeRef(t.Id, EmployeeType.Teacher, t.EmployeeCode, t.FullName, t.Designation, t.UserId, t.JoiningDate, t.RelievingDate, t.IsActive)).ToListAsync(ct);
        var staff = await db.Staff.AsNoTracking().Where(t => !activeOnly || t.IsActive)
            .Select(t => new EmployeeRef(t.Id, EmployeeType.Staff, t.EmployeeCode, t.FullName, t.Designation, t.UserId, t.JoiningDate, t.RelievingDate, t.IsActive)).ToListAsync(ct);
        return teachers.Concat(staff).OrderBy(e => e.Type).ThenBy(e => e.FullName).ToList();
    }

    public static async Task<EmployeeRef?> ForUserAsync(IAppDbContext db, Guid userId, CancellationToken ct) =>
        await db.Teachers.AsNoTracking().Where(t => t.UserId == userId && t.IsActive)
            .Select(t => new EmployeeRef(t.Id, EmployeeType.Teacher, t.EmployeeCode, t.FullName, t.Designation, t.UserId, t.JoiningDate, t.RelievingDate, t.IsActive)).FirstOrDefaultAsync(ct)
        ?? await db.Staff.AsNoTracking().Where(t => t.UserId == userId && t.IsActive)
            .Select(t => new EmployeeRef(t.Id, EmployeeType.Staff, t.EmployeeCode, t.FullName, t.Designation, t.UserId, t.JoiningDate, t.RelievingDate, t.IsActive)).FirstOrDefaultAsync(ct);

    public static async Task<EmployeeRef> GetAsync(IAppDbContext db, Guid id, EmployeeType type, CancellationToken ct) =>
        (type == EmployeeType.Teacher
            ? await db.Teachers.AsNoTracking().Where(t => t.Id == id).Select(t => new EmployeeRef(t.Id, EmployeeType.Teacher, t.EmployeeCode, t.FullName, t.Designation, t.UserId, t.JoiningDate, t.RelievingDate, t.IsActive)).FirstOrDefaultAsync(ct)
            : await db.Staff.AsNoTracking().Where(t => t.Id == id).Select(t => new EmployeeRef(t.Id, EmployeeType.Staff, t.EmployeeCode, t.FullName, t.Designation, t.UserId, t.JoiningDate, t.RelievingDate, t.IsActive)).FirstOrDefaultAsync(ct))
        ?? throw new NotFoundException("Employee");
}

/// <summary>
/// Teacher and staff attendance. The office marks the day (employees.manage); employees can also check in and out
/// themselves from the app when the school allows it (optionally only within a set distance of the campus).
/// Approved leave appears automatically.
/// </summary>
public sealed class StaffAttendanceService(IAppDbContext db, ICurrentUser caller, AttendanceSettingsService settingsService,
    AttendanceCalendar calendar, StaffLeaveService leave, ISpreadsheet sheets)
{
    private Guid UserId => caller.UserId ?? throw new UnauthorizedAppException("Not signed in.");
    private void RequireManage() { if (!caller.HasPermission(PermissionCatalog.Codes.EmployeesManage)) throw new ForbiddenException(); }

    public async Task<StaffDaySheet> DayAsync(DateOnly? date, CancellationToken ct)
    {
        RequireManage();
        var today = await calendar.TodayAsync(ct);
        var d = date ?? today;
        var cal = await calendar.RangeAsync(d, d, ct);
        var employees = (await EmployeeDirectory.AllAsync(db, false, ct))
            .Where(e => e.JoiningDate <= d && (e.RelievingDate is null || e.RelievingDate >= d) && (e.IsActive || e.RelievingDate is not null)).ToList();
        var rows = await db.EmployeeAttendance.AsNoTracking().Where(a => a.Date == d).ToListAsync(ct);
        var leaves = await ApprovedLeavesAsync(d, d, ct);
        return new StaffDaySheet(d, cal.IsWorkingDay(d), cal.Holiday(d), d <= today, employees.Select(e =>
        {
            var r = rows.FirstOrDefault(x => x.EmployeeId == e.Id && x.EmployeeType == e.Type);
            var l = leaves.FirstOrDefault(x => x.EmployeeId == e.Id && x.EmployeeType == e.Type);
            return new StaffAttendanceRow(e.Id, e.Type, e.Code, e.FullName, e.Designation, r?.Status, r?.CheckIn, r?.CheckOut, r?.Source, r?.Remarks,
                l?.Code, l?.IsHalfDay ?? false);
        }).ToList());
    }

    public async Task<StaffDaySheet> SaveDayAsync(SaveStaffAttendanceRequest req, CancellationToken ct)
    {
        RequireManage();
        var today = await calendar.TodayAsync(ct);
        if (req.Date > today) throw new BusinessRuleException("Attendance cannot be marked for a future date.");
        var session = await db.AcademicSessions.AsNoTracking().Where(s => s.StartDate <= req.Date && s.EndDate >= req.Date).FirstOrDefaultAsync(ct);
        if (session?.IsLocked == true) throw new BusinessRuleException("This academic session is closed, so its attendance is read-only.");

        var employees = (await EmployeeDirectory.AllAsync(db, false, ct)).ToDictionary(e => (e.Id, e.Type));
        foreach (var e in req.Entries)
        {
            if (!employees.TryGetValue((e.EmployeeId, e.EmployeeType), out var emp)) throw new BusinessRuleException("Unknown employee in the list.");
            if (emp.JoiningDate > req.Date || emp.RelievingDate < req.Date) throw new BusinessRuleException($"{emp.FullName} was not employed on {req.Date:dd MMM yyyy}.");
        }
        var keys = req.Entries.Select(e => e.EmployeeId).ToList();
        var existing = await db.EmployeeAttendance.Where(a => a.Date == req.Date && keys.Contains(a.EmployeeId)).ToListAsync(ct);
        foreach (var e in req.Entries)
        {
            var row = existing.FirstOrDefault(x => x.EmployeeId == e.EmployeeId && x.EmployeeType == e.EmployeeType);
            if (row is null) db.EmployeeAttendance.Add(row = new EmployeeAttendance { EmployeeId = e.EmployeeId, EmployeeType = e.EmployeeType, Date = req.Date });
            var changed = row.Status != e.Status || row.CheckIn != e.CheckIn || row.CheckOut != e.CheckOut;
            row.Status = e.Status;
            row.CheckIn = e.Status is AttendanceStatus.Absent or AttendanceStatus.Leave ? null : e.CheckIn;
            row.CheckOut = e.Status is AttendanceStatus.Absent or AttendanceStatus.Leave ? null : e.CheckOut;
            row.Remarks = string.IsNullOrWhiteSpace(e.Remarks) ? null : e.Remarks.Trim();
            if (changed) { row.Source = "manual"; row.MarkedByUserId = UserId; }      // edits are also in the audit log
        }
        await db.SaveChangesAsync(ct);
        return await DayAsync(req.Date, ct);
    }

    public async Task<StaffMonthlyReport> MonthlyAsync(int year, int month, EmployeeType? type, CancellationToken ct)
    {
        RequireManage();
        if (month is < 1 or > 12 || year is < 2000 or > 2100) throw new BusinessRuleException("Invalid month.");
        var from = new DateOnly(year, month, 1);
        var to = from.AddMonths(1).AddDays(-1);
        var cal = await calendar.RangeAsync(from, to, ct);
        var employees = (await EmployeeDirectory.AllAsync(db, false, ct))
            .Where(e => (type is null || e.Type == type) && e.JoiningDate <= to && (e.RelievingDate is null || e.RelievingDate >= from) && (e.IsActive || e.RelievingDate is not null)).ToList();
        var rows = (await db.EmployeeAttendance.AsNoTracking().Where(a => a.Date >= from && a.Date <= to).ToListAsync(ct))
            .ToLookup(a => (a.EmployeeId, a.EmployeeType));
        var days = cal.Dates().Select(d => new RegisterDay(d, cal.Kind(d))).ToList();
        var list = employees.Select(e =>
        {
            var mine = rows[(e.Id, e.Type)].ToDictionary(a => a.Date, a => a.Status);
            var codes = days.Select(d => mine.TryGetValue(d.Date, out var s) ? AttendanceMath.Code(s)
                : d.Date < e.JoiningDate || d.Date > e.RelievingDate ? "" : d.Kind == "holiday" ? "H" : d.Kind == "weekend" ? "—" : "").ToList();
            int C(AttendanceStatus s) => mine.Values.Count(v => v == s);
            var notMarked = days.Count(d => d.Kind == "working" && d.Date >= e.JoiningDate && (e.RelievingDate is null || d.Date <= e.RelievingDate) && !mine.ContainsKey(d.Date));
            return new StaffMonthRow(e.Id, e.Type, e.Code, e.FullName, e.Designation, codes, C(AttendanceStatus.Present), C(AttendanceStatus.Absent),
                C(AttendanceStatus.Late), C(AttendanceStatus.HalfDay), C(AttendanceStatus.Leave), notMarked);
        }).ToList();
        return new StaffMonthlyReport(year, month, days, list, cal.WorkingDays(to < cal.Today ? to : cal.Today));
    }

    public async Task<byte[]> MonthlyExcelAsync(int year, int month, EmployeeType? type, CancellationToken ct)
    {
        var r = await MonthlyAsync(year, month, type, ct);
        var headers = new List<string> { "Code", "Name", "Type", "Designation" };
        headers.AddRange(r.Days.Select(d => d.Date.Day.ToString()));
        headers.AddRange(["Present", "Late", "Half day", "Leave", "Absent", "Not marked"]);
        var rows = r.Employees.Select(e =>
        {
            var row = new List<object?> { e.EmployeeCode, e.FullName, e.EmployeeType.ToString(), e.Designation };
            row.AddRange(e.Codes);
            row.AddRange([e.Present, e.Late, e.HalfDay, e.Leave, e.Absent, e.NotMarked]);
            return (IReadOnlyList<object?>)row;
        }).ToList();
        return sheets.Write([new Sheet($"Staff {new DateOnly(year, month, 1):MMM yyyy}", headers, rows,
            ["P present · LT late · HD half day · LV leave · A absent · H holiday · — weekly off.", $"Working days so far: {r.WorkingDays}"])]);
    }

    // ---------------- Self service ----------------

    public async Task<MyStaffDay> MyDayAsync(CancellationToken ct)
    {
        var me = await EmployeeDirectory.ForUserAsync(db, UserId, ct) ?? throw new NotFoundException("Employee profile");
        var settings = await settingsService.GetAsync(ct);
        var timings = await calendar.TimingsAsync(ct);
        var today = await calendar.TodayAsync(ct);
        var from = new DateOnly(today.Year, today.Month, 1);
        var to = from.AddMonths(1).AddDays(-1);
        var cal = await calendar.RangeAsync(from, to, ct);
        var rows = await db.EmployeeAttendance.AsNoTracking().Where(a => a.EmployeeId == me.Id && a.EmployeeType == me.Type && a.Date >= from && a.Date <= to)
            .ToDictionaryAsync(a => a.Date, ct);
        rows.TryGetValue(today, out var t);
        var onLeave = (await ApprovedLeavesAsync(today, today, ct)).FirstOrDefault(l => l.EmployeeId == me.Id && l.EmployeeType == me.Type);
        var month = cal.Dates().Select(d =>
        {
            rows.TryGetValue(d, out var r);
            return new DayMark(d, d < me.JoiningDate ? "before-session" : cal.Kind(d), r?.Status, r?.CheckIn, r?.Remarks, cal.Holiday(d));
        }).ToList();
        return new MyStaffDay(me.Id, me.Type, me.FullName, me.Code, today, cal.IsWorkingDay(today), cal.Holiday(today), t?.Status, t?.CheckIn, t?.CheckOut,
            settings.StaffSelfCheckIn, settings.CampusRadiusMeters is not null,
            onLeave is null ? null : onLeave.IsHalfDay ? $"{onLeave.Code} (half day)" : onLeave.Code,
            timings.OfficeStartTime, month, await leave.BalancesForAsync(me.Id, me.Type, ct));
    }

    public async Task<MyStaffDay> CheckInAsync(LocationRequest loc, CancellationToken ct)
    {
        var (me, settings, today, now) = await SelfContextAsync(loc, ct);
        var cal = await calendar.RangeAsync(today, today, ct);
        if (!cal.IsWorkingDay(today)) throw new BusinessRuleException("Today is not a working day.");
        var onLeave = (await ApprovedLeavesAsync(today, today, ct)).FirstOrDefault(l => l.EmployeeId == me.Id && l.EmployeeType == me.Type);
        if (onLeave is { IsHalfDay: false }) throw new BusinessRuleException("You are on approved leave today.");

        var row = await db.EmployeeAttendance.FirstOrDefaultAsync(a => a.EmployeeId == me.Id && a.EmployeeType == me.Type && a.Date == today, ct);
        if (row?.CheckIn is not null) throw new BusinessRuleException($"You already checked in at {row.CheckIn:HH\\:mm}.");
        if (row is not null && row.Status is AttendanceStatus.Absent or AttendanceStatus.Leave && row.Source == "manual")
            throw new BusinessRuleException("The office has already marked your attendance for today.");

        var timings = await calendar.TimingsAsync(ct);
        var late = timings.OfficeStartTime is { } start && now > start.AddMinutes(settings.StaffLateAfterMinutes);
        var status = onLeave is not null ? AttendanceStatus.HalfDay : late ? AttendanceStatus.Late : AttendanceStatus.Present;
        if (row is null) db.EmployeeAttendance.Add(row = new EmployeeAttendance { EmployeeId = me.Id, EmployeeType = me.Type, Date = today });
        row.Status = status; row.CheckIn = now; row.Source = "app"; row.MarkedByUserId = UserId;
        await db.SaveChangesAsync(ct);
        return await MyDayAsync(ct);
    }

    public async Task<MyStaffDay> CheckOutAsync(LocationRequest loc, CancellationToken ct)
    {
        var (me, _, today, now) = await SelfContextAsync(loc, ct);
        var row = await db.EmployeeAttendance.FirstOrDefaultAsync(a => a.EmployeeId == me.Id && a.EmployeeType == me.Type && a.Date == today, ct);
        if (row?.CheckIn is null) throw new BusinessRuleException("Check in first.");
        if (row.CheckOut is not null) throw new BusinessRuleException($"You already checked out at {row.CheckOut:HH\\:mm}.");
        if (now <= row.CheckIn) throw new BusinessRuleException("Check-out must be after check-in.");
        row.CheckOut = now;
        await db.SaveChangesAsync(ct);
        return await MyDayAsync(ct);
    }

    private async Task<(EmployeeRef Me, AttendanceSettings Settings, DateOnly Today, TimeOnly Now)> SelfContextAsync(LocationRequest loc, CancellationToken ct)
    {
        var me = await EmployeeDirectory.ForUserAsync(db, UserId, ct) ?? throw new NotFoundException("Employee profile");
        var settings = await settingsService.GetAsync(ct);
        if (!settings.StaffSelfCheckIn) throw new BusinessRuleException("Self check-in is turned off for your school. The office marks staff attendance.");
        if (settings.CampusRadiusMeters is { } radius)
        {
            if (loc.Latitude is null || loc.Longitude is null) throw new BusinessRuleException("Allow location access to check in. Your school only accepts check-in from the campus.");
            var dist = AttendanceMath.DistanceMeters((double)loc.Latitude, (double)loc.Longitude, (double)settings.CampusLatitude!, (double)settings.CampusLongitude!);
            if (dist > radius) throw new BusinessRuleException($"You seem to be about {Math.Round(dist / 1000, 1)} km from school. Check in from the campus (within {radius} m).");
        }
        var local = await calendar.LocalNowAsync(ct);
        return (me, settings, DateOnly.FromDateTime(local), new TimeOnly(local.Hour, local.Minute));
    }

    private sealed record LeaveOnDay(Guid EmployeeId, EmployeeType EmployeeType, string Code, bool IsHalfDay);

    private async Task<List<LeaveOnDay>> ApprovedLeavesAsync(DateOnly from, DateOnly to, CancellationToken ct) =>
        await db.EmployeeLeaves.AsNoTracking().Where(l => l.Status == LeaveStatus.Approved && l.FromDate <= to && l.ToDate >= from)
            .Select(l => new LeaveOnDay(l.EmployeeId, l.EmployeeType, l.LeaveType.Code, l.IsHalfDay)).ToListAsync(ct);
}

/// <summary>
/// Staff leave: school-defined leave types with yearly quotas, balances per academic session (quota + adjustments −
/// approved − pending), applications by the employee, review by leave.approve holders (never one's own).
/// Approved leave is written onto staff attendance; Phase 9 uses it for salary (paid vs unpaid leave).
/// </summary>
public sealed class StaffLeaveService(IAppDbContext db, ICurrentUser caller, AttendanceSettingsService settingsService,
    AttendanceCalendar calendar, IClock clock, ISpreadsheet sheets)
{
    private Guid UserId => caller.UserId ?? throw new UnauthorizedAppException("Not signed in.");
    private bool CanManage => caller.HasPermission(PermissionCatalog.Codes.EmployeesManage);
    private bool CanApprove => caller.HasPermission(PermissionCatalog.Codes.LeaveApprove);

    // ---------------- Leave types ----------------

    public async Task<IReadOnlyList<LeaveTypeItem>> TypesAsync(bool activeOnly, CancellationToken ct) =>
        await db.LeaveTypes.AsNoTracking().Where(t => !activeOnly || t.IsActive).OrderBy(t => t.Code)
            .Select(t => new LeaveTypeItem(t.Id, t.Code, t.Name, t.AnnualQuota, t.IsPaid, t.AllowHalfDay, t.AppliesTo, t.IsActive)).ToListAsync(ct);

    public async Task<LeaveTypeItem> SaveTypeAsync(Guid? id, SaveLeaveTypeRequest req, CancellationToken ct)
    {
        if (!CanManage) throw new ForbiddenException();
        var code = req.Code.Trim().ToUpperInvariant();
        if (await db.LeaveTypes.AnyAsync(t => t.Code == code && t.Id != id, ct)) throw new ConflictException($"Leave type {code} already exists.");
        LeaveType t;
        if (id is null) db.LeaveTypes.Add(t = new LeaveType());
        else t = await db.LeaveTypes.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Leave type");
        t.Code = code; t.Name = req.Name.Trim(); t.AnnualQuota = req.AnnualQuota; t.IsPaid = req.IsPaid; t.AllowHalfDay = req.AllowHalfDay;
        t.AppliesTo = req.AppliesTo; t.IsActive = req.IsActive;
        await db.SaveChangesAsync(ct);
        return new LeaveTypeItem(t.Id, t.Code, t.Name, t.AnnualQuota, t.IsPaid, t.AllowHalfDay, t.AppliesTo, t.IsActive);
    }

    public async Task DeleteTypeAsync(Guid id, CancellationToken ct)
    {
        if (!CanManage) throw new ForbiddenException();
        var t = await db.LeaveTypes.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Leave type");
        if (await db.EmployeeLeaves.AnyAsync(l => l.LeaveTypeId == id, ct) || await db.LeaveBalanceAdjustments.AnyAsync(a => a.LeaveTypeId == id, ct))
            throw new BusinessRuleException("This leave type has been used. Mark it inactive instead, so past records keep their meaning.");
        db.LeaveTypes.Remove(t);
        await db.SaveChangesAsync(ct);
    }

    // ---------------- Balances ----------------

    public async Task<IReadOnlyList<LeaveBalance>> BalancesForAsync(Guid employeeId, EmployeeType type, CancellationToken ct)
    {
        var session = await CurrentSessionAsync(ct);
        return (await BalancesAsync([(employeeId, type)], session.Id, ct))[(employeeId, type)];
    }

    public async Task<IReadOnlyList<EmployeeBalances>> AllBalancesAsync(EmployeeType? type, CancellationToken ct)
    {
        if (!CanManage && !CanApprove) throw new ForbiddenException();
        var session = await CurrentSessionAsync(ct);
        var employees = (await EmployeeDirectory.AllAsync(db, true, ct)).Where(e => type is null || e.Type == type).ToList();
        var map = await BalancesAsync(employees.Select(e => (e.Id, e.Type)).ToList(), session.Id, ct);
        return employees.Select(e => new EmployeeBalances(e.Id, e.Type, e.Code, e.FullName, map[(e.Id, e.Type)])).ToList();
    }

    public async Task<IReadOnlyList<LeaveBalance>> AdjustAsync(AdjustBalanceRequest req, CancellationToken ct)
    {
        if (!CanManage) throw new ForbiddenException();
        var session = await CurrentSessionAsync(ct);
        if (session.IsLocked) throw new BusinessRuleException("The current session is closed.");
        await EmployeeDirectory.GetAsync(db, req.EmployeeId, req.EmployeeType, ct);
        var lt = await db.LeaveTypes.FirstOrDefaultAsync(t => t.Id == req.LeaveTypeId, ct) ?? throw new NotFoundException("Leave type");
        if (lt.AnnualQuota is null) throw new BusinessRuleException($"{lt.Name} has no quota, so there is no balance to adjust.");
        db.LeaveBalanceAdjustments.Add(new LeaveBalanceAdjustment { EmployeeId = req.EmployeeId, EmployeeType = req.EmployeeType, LeaveTypeId = req.LeaveTypeId,
            AcademicSessionId = session.Id, Days = req.Days, Reason = req.Reason.Trim() });
        await db.SaveChangesAsync(ct);
        return await BalancesForAsync(req.EmployeeId, req.EmployeeType, ct);
    }

    private async Task<Dictionary<(Guid, EmployeeType), IReadOnlyList<LeaveBalance>>> BalancesAsync(IReadOnlyList<(Guid Id, EmployeeType Type)> employees,
        Guid sessionId, CancellationToken ct)
    {
        var types = await db.LeaveTypes.AsNoTracking().Where(t => t.IsActive).OrderBy(t => t.Code).ToListAsync(ct);
        var ids = employees.Select(e => e.Id).ToList();
        var leaves = await db.EmployeeLeaves.AsNoTracking()
            .Where(l => ids.Contains(l.EmployeeId) && l.AcademicSessionId == sessionId && (l.Status == LeaveStatus.Approved || l.Status == LeaveStatus.Pending))
            .Select(l => new { l.EmployeeId, l.EmployeeType, l.LeaveTypeId, l.Status, l.Days }).ToListAsync(ct);
        var adjustments = await db.LeaveBalanceAdjustments.AsNoTracking().Where(a => ids.Contains(a.EmployeeId) && a.AcademicSessionId == sessionId)
            .Select(a => new { a.EmployeeId, a.EmployeeType, a.LeaveTypeId, a.Days }).ToListAsync(ct);

        var result = new Dictionary<(Guid, EmployeeType), IReadOnlyList<LeaveBalance>>();
        foreach (var (id, type) in employees)
        {
            result[(id, type)] = types.Where(t => t.AppliesTo is null || t.AppliesTo == type).Select(t =>
            {
                var mine = leaves.Where(l => l.EmployeeId == id && l.EmployeeType == type && l.LeaveTypeId == t.Id).ToList();
                var used = mine.Where(l => l.Status == LeaveStatus.Approved).Sum(l => l.Days);
                var pending = mine.Where(l => l.Status == LeaveStatus.Pending).Sum(l => l.Days);
                var adj = adjustments.Where(a => a.EmployeeId == id && a.EmployeeType == type && a.LeaveTypeId == t.Id).Sum(a => a.Days);
                return new LeaveBalance(t.Id, t.Code, t.Name, t.AnnualQuota, adj, used, pending, t.AnnualQuota is null ? null : t.AnnualQuota + adj - used - pending);
            }).ToList();
        }
        return result;
    }

    // ---------------- Applications ----------------

    public async Task<MyLeave> MineAsync(CancellationToken ct)
    {
        var me = await EmployeeDirectory.ForUserAsync(db, UserId, ct) ?? throw new NotFoundException("Employee profile");
        var session = await CurrentSessionAsync(ct);
        var types = (await TypesAsync(true, ct)).Where(t => t.AppliesTo is null || t.AppliesTo == me.Type).ToList();
        var ids = await db.EmployeeLeaves.AsNoTracking().Where(l => l.EmployeeId == me.Id && l.EmployeeType == me.Type)
            .OrderByDescending(l => l.FromDate).Take(50).Select(l => l.Id).ToListAsync(ct);
        return new MyLeave(me.Id, me.Type, session.Name, types, await BalancesForAsync(me.Id, me.Type, ct), await ProjectAsync(ids, ct));
    }

    public async Task<StaffLeaveItem> ApplyAsync(ApplyStaffLeaveRequest req, CancellationToken ct)
    {
        var me = await EmployeeDirectory.ForUserAsync(db, UserId, ct) ?? throw new NotFoundException("Employee profile");
        var settings = await settingsService.GetAsync(ct);
        var session = await CurrentSessionAsync(ct);
        if (session.IsLocked) throw new BusinessRuleException("The current session is closed.");
        if (req.FromDate < session.StartDate || req.ToDate > session.EndDate)
            throw new BusinessRuleException($"Leave must fall within session {session.Name} ({session.StartDate:dd MMM yyyy} – {session.EndDate:dd MMM yyyy}).");
        var today = await calendar.TodayAsync(ct);
        if (req.FromDate < today.AddDays(-settings.MaxBackdatedLeaveDays))
            throw new BusinessRuleException($"Leave can start at most {settings.MaxBackdatedLeaveDays} days ago. Ask the office to record older leave.");

        var lt = await db.LeaveTypes.AsNoTracking().FirstOrDefaultAsync(t => t.Id == req.LeaveTypeId && t.IsActive, ct) ?? throw new NotFoundException("Leave type");
        if (lt.AppliesTo is not null && lt.AppliesTo != me.Type) throw new BusinessRuleException($"{lt.Name} is not available for {me.Type.ToString().ToLowerInvariant()}s.");
        if (req.IsHalfDay && !lt.AllowHalfDay) throw new BusinessRuleException($"{lt.Name} cannot be taken as a half day.");

        var days = await WorkingDaysAsync(req.FromDate, req.ToDate, req.IsHalfDay, ct);
        if (days == 0) throw new BusinessRuleException("These dates are all holidays or non-working days.");
        if (await db.EmployeeLeaves.AnyAsync(l => l.EmployeeId == me.Id && l.EmployeeType == me.Type && l.FromDate <= req.ToDate && l.ToDate >= req.FromDate
                && (l.Status == LeaveStatus.Pending || l.Status == LeaveStatus.Approved), ct))
            throw new BusinessRuleException("You already have leave applied for some of these dates.");
        var balance = (await BalancesForAsync(me.Id, me.Type, ct)).FirstOrDefault(b => b.LeaveTypeId == lt.Id);
        if (balance?.Available is { } available && days > available)
            throw new BusinessRuleException($"Not enough {lt.Name}: {days:0.#} day(s) requested, {available:0.#} available (pending requests count against the balance).");

        var leave = new EmployeeLeave
        {
            EmployeeId = me.Id, EmployeeType = me.Type, LeaveTypeId = lt.Id, AcademicSessionId = session.Id, FromDate = req.FromDate, ToDate = req.ToDate,
            IsHalfDay = req.IsHalfDay, Days = days, Reason = req.Reason.Trim(), AppliedByUserId = UserId
        };
        db.EmployeeLeaves.Add(leave);
        await db.SaveChangesAsync(ct);
        return (await ProjectAsync([leave.Id], ct)).Single();
    }

    public async Task<PagedResult<StaffLeaveItem>> ListAsync(LeaveStatus? status, Guid? leaveTypeId, DateOnly? from, DateOnly? to, int page, int pageSize, CancellationToken ct)
    {
        if (!CanApprove && !CanManage) throw new ForbiddenException();
        page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 1, 100);
        var q = Filter(status, leaveTypeId, from, to);
        var total = await q.CountAsync(ct);
        var ids = await q.OrderBy(l => l.Status == LeaveStatus.Pending ? 0 : 1).ThenByDescending(l => l.FromDate)
            .Skip((page - 1) * pageSize).Take(pageSize).Select(l => l.Id).ToListAsync(ct);
        return new PagedResult<StaffLeaveItem>(await ProjectAsync(ids, ct), page, pageSize, total);
    }

    public async Task<byte[]> ExportAsync(LeaveStatus? status, Guid? leaveTypeId, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        if (!CanApprove && !CanManage) throw new ForbiddenException();
        var ids = await Filter(status, leaveTypeId, from, to).OrderBy(l => l.FromDate).Take(5000).Select(l => l.Id).ToListAsync(ct);
        var items = await ProjectAsync(ids, ct);
        var rows = items.Select(i => (IReadOnlyList<object?>)new object?[]
        { i.EmployeeCode, i.EmployeeName, i.EmployeeType.ToString(), i.LeaveCode, i.FromDate.ToString("dd-MM-yyyy"), i.ToDate.ToString("dd-MM-yyyy"),
          i.IsHalfDay ? "Yes" : "No", i.Days, i.Status.ToString(), i.Reason, i.ReviewedByName, i.ReviewComment }).ToList();
        return sheets.Write([new Sheet("Staff leave", ["Code", "Name", "Type", "Leave", "From", "To", "Half day", "Days", "Status", "Reason", "Reviewed by", "Comment"], rows)]);
    }

    public async Task<StaffLeaveItem> ReviewAsync(Guid id, bool approve, string? comment, CancellationToken ct)
    {
        if (!CanApprove) throw new ForbiddenException();
        var leave = await db.EmployeeLeaves.Include(l => l.LeaveType).FirstOrDefaultAsync(l => l.Id == id, ct) ?? throw new NotFoundException("Leave application");
        if (leave.AppliedByUserId == UserId) throw new BusinessRuleException("You cannot review your own leave application.");
        if (leave.Status != LeaveStatus.Pending) throw new BusinessRuleException($"This application is already {leave.Status.ToString().ToLowerInvariant()}.");
        if (!approve && string.IsNullOrWhiteSpace(comment)) throw new BusinessRuleException("Give a reason when rejecting leave.");

        if (approve && leave.LeaveType.AnnualQuota is not null)
        {
            var b = (await BalancesAsync([(leave.EmployeeId, leave.EmployeeType)], leave.AcademicSessionId, ct))[(leave.EmployeeId, leave.EmployeeType)]
                .FirstOrDefault(x => x.LeaveTypeId == leave.LeaveTypeId);
            // Pending requests (this one included) already count against the balance, so it must not be negative.
            if (b is not null && b.Available < 0)
                throw new BusinessRuleException($"Approving this would take {leave.LeaveType.Name} below zero.");
        }

        leave.Status = approve ? LeaveStatus.Approved : LeaveStatus.Rejected;
        leave.ReviewedBy = UserId; leave.ReviewedAt = clock.UtcNow; leave.ReviewComment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();

        if (approve)
        {
            var cal = await calendar.RangeAsync(leave.FromDate, leave.ToDate, ct);
            var dates = cal.WorkingDates().ToList();
            var existing = await db.EmployeeAttendance.Where(a => a.EmployeeId == leave.EmployeeId && a.EmployeeType == leave.EmployeeType && dates.Contains(a.Date)).ToListAsync(ct);
            foreach (var d in dates)
            {
                var row = existing.FirstOrDefault(a => a.Date == d);
                if (row is null) db.EmployeeAttendance.Add(row = new EmployeeAttendance { EmployeeId = leave.EmployeeId, EmployeeType = leave.EmployeeType, Date = d });
                row.Status = leave.IsHalfDay ? AttendanceStatus.HalfDay : AttendanceStatus.Leave;
                if (!leave.IsHalfDay) { row.CheckIn = null; row.CheckOut = null; }
                row.Source = "leave"; row.Remarks = $"{leave.LeaveType.Code} approved"; row.MarkedByUserId = UserId;
            }
        }
        await db.SaveChangesAsync(ct);
        return (await ProjectAsync([leave.Id], ct)).Single();
    }

    public async Task<StaffLeaveItem> CancelAsync(Guid id, CancellationToken ct)
    {
        var leave = await db.EmployeeLeaves.FirstOrDefaultAsync(l => l.Id == id, ct) ?? throw new NotFoundException("Leave application");
        var today = await calendar.TodayAsync(ct);
        if (leave.AppliedByUserId != UserId) throw new NotFoundException("Leave application");
        if (!(leave.Status == LeaveStatus.Pending || (leave.Status == LeaveStatus.Approved && leave.FromDate > today)))
            throw new BusinessRuleException("Only pending leave, or approved leave that hasn't started, can be cancelled.");
        if (leave.Status == LeaveStatus.Approved)
        {
            var rows = await db.EmployeeAttendance.Where(a => a.EmployeeId == leave.EmployeeId && a.EmployeeType == leave.EmployeeType
                && a.Date >= leave.FromDate && a.Date <= leave.ToDate && a.Source == "leave").ToListAsync(ct);
            db.EmployeeAttendance.RemoveRange(rows);
        }
        leave.Status = LeaveStatus.Cancelled;
        await db.SaveChangesAsync(ct);
        return (await ProjectAsync([leave.Id], ct)).Single();
    }

    // ---------------- helpers ----------------

    private IQueryable<EmployeeLeave> Filter(LeaveStatus? status, Guid? leaveTypeId, DateOnly? from, DateOnly? to)
    {
        var q = db.EmployeeLeaves.AsNoTracking();
        if (status is not null) q = q.Where(l => l.Status == status);
        if (leaveTypeId is not null) q = q.Where(l => l.LeaveTypeId == leaveTypeId);
        if (from is not null) q = q.Where(l => l.ToDate >= from);
        if (to is not null) q = q.Where(l => l.FromDate <= to);
        return q;
    }

    private async Task<decimal> WorkingDaysAsync(DateOnly from, DateOnly to, bool halfDay, CancellationToken ct)
    {
        var cal = await calendar.RangeAsync(from, to, ct);
        var n = cal.WorkingDates().Count();
        return halfDay ? (n == 0 ? 0 : 0.5m) : n;
    }

    private async Task<AcademicSession> CurrentSessionAsync(CancellationToken ct) =>
        await db.AcademicSessions.AsNoTracking().FirstOrDefaultAsync(s => s.IsCurrent, ct) ?? throw new BusinessRuleException("There is no current academic session.");

    private async Task<List<StaffLeaveItem>> ProjectAsync(IReadOnlyList<Guid> ids, CancellationToken ct)
    {
        if (ids.Count == 0) return [];
        var rows = await db.EmployeeLeaves.AsNoTracking().Where(l => ids.Contains(l.Id))
            .Select(l => new { L = l, l.LeaveType.Code, l.LeaveType.Name }).ToListAsync(ct);
        var employees = (await EmployeeDirectory.AllAsync(db, false, ct)).ToDictionary(e => (e.Id, e.Type));
        var reviewers = rows.Where(r => r.L.ReviewedBy != null).Select(r => r.L.ReviewedBy!.Value).Distinct().ToList();
        var names = await db.Users.IgnoreQueryFilters().AsNoTracking().Where(u => reviewers.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var today = await calendar.TodayAsync(ct);
        return ids.Select(id =>
        {
            var r = rows.First(x => x.L.Id == id);
            var l = r.L;
            employees.TryGetValue((l.EmployeeId, l.EmployeeType), out var e);
            return new StaffLeaveItem(l.Id, l.EmployeeId, l.EmployeeType, e?.Code ?? "", e?.FullName ?? "—", l.LeaveTypeId, r.Code, r.Name, l.FromDate, l.ToDate,
                l.IsHalfDay, l.Days, l.Reason, l.Status, l.CreatedAt, l.ReviewedBy is null ? null : names.GetValueOrDefault(l.ReviewedBy.Value), l.ReviewedAt,
                l.ReviewComment, l.Status == LeaveStatus.Pending && CanApprove && l.AppliedByUserId != caller.UserId,
                l.AppliedByUserId == caller.UserId && (l.Status == LeaveStatus.Pending || (l.Status == LeaveStatus.Approved && l.FromDate > today)));
        }).ToList();
    }
}
