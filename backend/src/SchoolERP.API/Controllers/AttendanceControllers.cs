using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SchoolERP.API.Security;
using SchoolERP.Application.Attendance;
using SchoolERP.Application.Common;
using SchoolERP.Domain.Enums;
using P = SchoolERP.Domain.Authorization.PermissionCatalog.Codes;

namespace SchoolERP.API.Controllers;

file static class Xlsx
{
    public const string Mime = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
}

/// <summary>Student attendance: registers, corrections, summaries and reports.</summary>
[ApiController]
[Route("api/v1/attendance")]
public class AttendanceController(StudentAttendanceService attendance, AttendanceSettingsService settings, AttendanceReportService reports) : ControllerBase
{
    [HttpGet("settings"), Authorize(Policies.SchoolMember)]
    public Task<AttendanceSettings> GetSettings(CancellationToken ct) => settings.GetAsync(ct);

    [HttpPut("settings"), HasPermission(P.SchoolManage)]
    public Task<AttendanceSettings> SaveSettings(AttendanceSettings req, CancellationToken ct) => settings.SaveAsync(req, ct);

    /// <summary>Sections the caller can see for a date (default today), with marking status and counts.</summary>
    [HttpGet("sections"), HasPermission(P.AttendanceRead)]
    public Task<SectionsForDate> Sections([FromQuery] DateOnly? date, CancellationToken ct) => attendance.SectionsAsync(date, ct);

    [HttpGet("register"), HasPermission(P.AttendanceRead)]
    public Task<AttendanceSheet> Register([FromQuery] Guid sectionId, [FromQuery] DateOnly? date, [FromQuery] int period, CancellationToken ct) =>
        attendance.GetSheetAsync(sectionId, date, period, ct);

    /// <summary>Submit or correct a register. Every student on the roll must be included.</summary>
    [HttpPost("register"), HasPermission(P.AttendanceRead)]
    public Task<AttendanceSheet> SaveRegister(SaveRegisterRequest req, CancellationToken ct) => attendance.SaveSheetAsync(req, ct);

    /// <summary>Let the teacher change today's register again after the cut-off (until the end of the day).</summary>
    [HttpPost("register/reopen"), HasPermission(P.AttendanceEdit)]
    public Task<AttendanceSheet> Reopen(ReopenRegisterRequest req, CancellationToken ct) => attendance.ReopenAsync(req, ct);

    [HttpGet("corrections"), HasPermission(P.AttendanceRead)]
    public Task<IReadOnlyList<CorrectionItem>> Corrections([FromQuery] Guid sectionId, [FromQuery] DateOnly date, CancellationToken ct) =>
        attendance.CorrectionsAsync(sectionId, date, ct);

    /// <summary>Day-by-day marks for a student (default: this month) plus session-to-date percentage.</summary>
    [HttpGet("students/{id:guid}"), HasPermission(P.AttendanceRead)]
    public Task<StudentAttendanceSummary> Student(Guid id, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, CancellationToken ct) =>
        attendance.StudentSummaryAsync(id, from, to, ct);

    [HttpGet("reports/daily"), HasPermission(P.AttendanceRead)]
    public Task<DailyReport> Daily([FromQuery] DateOnly? date, CancellationToken ct) => reports.DailyAsync(date, ct);

    [HttpGet("reports/daily/export"), HasPermission(P.AttendanceRead)]
    public async Task<IActionResult> DailyExport([FromQuery] DateOnly? date, CancellationToken ct) =>
        File(await reports.DailyExcelAsync(date, ct), Xlsx.Mime, $"attendance-{date ?? DateOnly.FromDateTime(DateTime.UtcNow):yyyy-MM-dd}.xlsx");

    [HttpGet("reports/monthly"), HasPermission(P.AttendanceRead)]
    public Task<MonthlyRegister> Monthly([FromQuery] Guid sectionId, [FromQuery] int year, [FromQuery] int month, CancellationToken ct) =>
        reports.MonthlyAsync(sectionId, year, month, ct);

    [HttpGet("reports/monthly/export"), HasPermission(P.AttendanceRead)]
    public async Task<IActionResult> MonthlyExport([FromQuery] Guid sectionId, [FromQuery] int year, [FromQuery] int month, CancellationToken ct)
    {
        var (content, name) = await reports.MonthlyExcelAsync(sectionId, year, month, ct);
        return File(content, Xlsx.Mime, name);
    }

    [HttpGet("reports/low"), HasPermission(P.AttendanceRead)]
    public Task<LowAttendanceReport> Low([FromQuery] decimal? threshold, [FromQuery] Guid? classId, [FromQuery] Guid? sectionId,
        [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, CancellationToken ct) => reports.LowAsync(threshold, classId, sectionId, from, to, ct);

    [HttpGet("reports/low/export"), HasPermission(P.AttendanceRead)]
    public async Task<IActionResult> LowExport([FromQuery] decimal? threshold, [FromQuery] Guid? classId, [FromQuery] Guid? sectionId,
        [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, CancellationToken ct) =>
        File(await reports.LowExcelAsync(threshold, classId, sectionId, from, to, ct), Xlsx.Mime, "low-attendance.xlsx");
}

/// <summary>Student leave requests. Parents apply for their children; class teachers and leave approvers review.</summary>
[ApiController]
[Route("api/v1/attendance/leave-requests")]
[Authorize(Policies.SchoolMember)]
public class StudentLeaveController(StudentLeaveService leave) : ControllerBase
{
    [HttpGet]
    public Task<PagedResult<StudentLeaveItem>> List([FromQuery] LeaveStatus? status, [FromQuery] Guid? studentId, [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20, CancellationToken ct = default) => leave.ListAsync(status, studentId, page, pageSize, ct);

    [HttpPost]
    public Task<StudentLeaveItem> Apply(ApplyStudentLeaveRequest req, CancellationToken ct) => leave.ApplyAsync(req, ct);

    [HttpPost("{id:guid}/approve")]
    public Task<StudentLeaveItem> Approve(Guid id, ReviewRequest req, CancellationToken ct) => leave.ReviewAsync(id, true, req.Comment, ct);

    [HttpPost("{id:guid}/reject")]
    public Task<StudentLeaveItem> Reject(Guid id, ReviewRequest req, CancellationToken ct) => leave.ReviewAsync(id, false, req.Comment, ct);

    [HttpPost("{id:guid}/cancel")]
    public Task<StudentLeaveItem> Cancel(Guid id, CancellationToken ct) => leave.CancelAsync(id, ct);
}

/// <summary>Teacher and staff attendance (office).</summary>
[ApiController]
[Route("api/v1/staff-attendance")]
public class StaffAttendanceController(StaffAttendanceService staff) : ControllerBase
{
    [HttpGet, HasPermission(P.EmployeesManage)]
    public Task<StaffDaySheet> Day([FromQuery] DateOnly? date, CancellationToken ct) => staff.DayAsync(date, ct);

    [HttpPost, HasPermission(P.EmployeesManage)]
    public Task<StaffDaySheet> Save(SaveStaffAttendanceRequest req, CancellationToken ct) => staff.SaveDayAsync(req, ct);

    [HttpGet("monthly"), HasPermission(P.EmployeesManage)]
    public Task<StaffMonthlyReport> Monthly([FromQuery] int year, [FromQuery] int month, [FromQuery] EmployeeType? type, CancellationToken ct) =>
        staff.MonthlyAsync(year, month, type, ct);

    [HttpGet("monthly/export"), HasPermission(P.EmployeesManage)]
    public async Task<IActionResult> MonthlyExport([FromQuery] int year, [FromQuery] int month, [FromQuery] EmployeeType? type, CancellationToken ct) =>
        File(await staff.MonthlyExcelAsync(year, month, type, ct), Xlsx.Mime, $"staff-attendance-{year}-{month:00}.xlsx");
}

/// <summary>Leave types, applications, reviews and balances for teachers and staff.</summary>
[ApiController]
[Route("api/v1")]
[Authorize(Policies.SchoolMember)]
public class StaffLeaveController(StaffLeaveService leave) : ControllerBase
{
    [HttpGet("leave-types")]
    public Task<IReadOnlyList<LeaveTypeItem>> Types([FromQuery] bool activeOnly = false, CancellationToken ct = default) => leave.TypesAsync(activeOnly, ct);

    [HttpPost("leave-types"), HasPermission(P.EmployeesManage)]
    public Task<LeaveTypeItem> CreateType(SaveLeaveTypeRequest req, CancellationToken ct) => leave.SaveTypeAsync(null, req, ct);

    [HttpPut("leave-types/{id:guid}"), HasPermission(P.EmployeesManage)]
    public Task<LeaveTypeItem> UpdateType(Guid id, SaveLeaveTypeRequest req, CancellationToken ct) => leave.SaveTypeAsync(id, req, ct);

    [HttpDelete("leave-types/{id:guid}"), HasPermission(P.EmployeesManage)]
    public async Task<IActionResult> DeleteType(Guid id, CancellationToken ct) { await leave.DeleteTypeAsync(id, ct); return NoContent(); }

    [HttpGet("staff-leave")]
    public Task<PagedResult<StaffLeaveItem>> List([FromQuery] LeaveStatus? status, [FromQuery] Guid? leaveTypeId, [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to, [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default) =>
        leave.ListAsync(status, leaveTypeId, from, to, page, pageSize, ct);

    [HttpGet("staff-leave/export")]
    public async Task<IActionResult> Export([FromQuery] LeaveStatus? status, [FromQuery] Guid? leaveTypeId, [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to, CancellationToken ct) =>
        File(await leave.ExportAsync(status, leaveTypeId, from, to, ct), Xlsx.Mime, "staff-leave.xlsx");

    [HttpPost("staff-leave/{id:guid}/approve"), HasPermission(P.LeaveApprove)]
    public Task<StaffLeaveItem> Approve(Guid id, ReviewRequest req, CancellationToken ct) => leave.ReviewAsync(id, true, req.Comment, ct);

    [HttpPost("staff-leave/{id:guid}/reject"), HasPermission(P.LeaveApprove)]
    public Task<StaffLeaveItem> Reject(Guid id, ReviewRequest req, CancellationToken ct) => leave.ReviewAsync(id, false, req.Comment, ct);

    [HttpGet("staff-leave/balances")]
    public Task<IReadOnlyList<EmployeeBalances>> Balances([FromQuery] EmployeeType? type, CancellationToken ct) => leave.AllBalancesAsync(type, ct);

    [HttpPost("staff-leave/adjustments"), HasPermission(P.EmployeesManage)]
    public Task<IReadOnlyList<LeaveBalance>> Adjust(AdjustBalanceRequest req, CancellationToken ct) => leave.AdjustAsync(req, ct);

    // ----- the signed-in employee -----

    [HttpGet("me/leave")]
    public Task<MyLeave> Mine(CancellationToken ct) => leave.MineAsync(ct);

    [HttpPost("me/leave")]
    public Task<StaffLeaveItem> Apply(ApplyStaffLeaveRequest req, CancellationToken ct) => leave.ApplyAsync(req, ct);

    [HttpPost("me/leave/{id:guid}/cancel")]
    public Task<StaffLeaveItem> Cancel(Guid id, CancellationToken ct) => leave.CancelAsync(id, ct);
}

/// <summary>Self check-in/out and the employee's own month.</summary>
[ApiController]
[Route("api/v1/me/staff")]
[Authorize(Policies.SchoolMember)]
public class MyStaffAttendanceController(StaffAttendanceService staff) : ControllerBase
{
    [HttpGet]
    public Task<MyStaffDay> Today(CancellationToken ct) => staff.MyDayAsync(ct);

    [HttpPost("check-in")]
    public Task<MyStaffDay> CheckIn(LocationRequest req, CancellationToken ct) => staff.CheckInAsync(req, ct);

    [HttpPost("check-out")]
    public Task<MyStaffDay> CheckOut(LocationRequest req, CancellationToken ct) => staff.CheckOutAsync(req, ct);
}
