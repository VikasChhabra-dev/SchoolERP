using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SchoolERP.API.Security;
using SchoolERP.Application.Configuration;
using SchoolERP.Application.Timetabling;
using P = SchoolERP.Domain.Authorization.PermissionCatalog.Codes;

namespace SchoolERP.API.Controllers;

file static class Mime
{
    public const string Xlsx = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    public const string Pdf = "application/pdf";
}

/// <summary>
/// Timetables. Reading needs timetable.read (students and parents only their own section); changing timetables, the
/// bell schedule and cover needs timetable.manage. Finer rules are in the services.
/// </summary>
[ApiController]
[Route("api/v1/timetable")]
public class TimetableController(TimetableSettingsService settings, TimetableService timetables, TimetableViewService views, TimetableReportService reports,
    TimetableAccess access) : ControllerBase
{
    // ----- bell schedule -----

    [HttpGet("settings"), HasPermission(P.TimetableRead)]
    public Task<TimetableSettingsView> Settings(CancellationToken ct) => settings.ViewAsync(ct);

    [HttpPut("settings"), HasPermission(P.TimetableManage)]
    public Task<TimetableSettingsView> SaveSettings(TimetableSettings req, CancellationToken ct) => settings.SaveAsync(req, ct);

    // ----- section timetables (staff) -----

    [HttpGet("overview"), HasPermission(P.TimetableRead)]
    public Task<TimetableOverview> Overview([FromQuery] Guid? sessionId, CancellationToken ct) => timetables.OverviewAsync(sessionId, ct);

    [HttpGet("sections/{id:guid}"), HasPermission(P.TimetableRead)]
    public Task<TimetableEditor> Editor(Guid id, [FromQuery] Guid? versionId, CancellationToken ct) => timetables.EditorAsync(id, versionId, ct);

    [HttpPost("sections/{id:guid}/draft"), HasPermission(P.TimetableManage)]
    public Task<TimetableEditor> NewDraft(Guid id, NewDraftRequest req, CancellationToken ct) => timetables.NewDraftAsync(id, req, ct);

    [HttpPut("sections/{id:guid}/draft"), HasPermission(P.TimetableManage)]
    public Task<TimetableEditor> SaveDraft(Guid id, SaveDraftRequest req, CancellationToken ct) => timetables.SaveDraftAsync(id, req, ct);

    [HttpDelete("sections/{id:guid}/draft"), HasPermission(P.TimetableManage)]
    public async Task<IActionResult> DiscardDraft(Guid id, CancellationToken ct) { await timetables.DiscardDraftAsync(id, ct); return NoContent(); }

    [HttpPost("sections/{id:guid}/publish"), HasPermission(P.TimetableManage)]
    public Task<PublishResult> Publish(Guid id, PublishRequest req, CancellationToken ct) => timetables.PublishAsync(id, req, ct);

    [HttpPost("generate"), HasPermission(P.TimetableManage)]
    public Task<GenerateResult> Generate(GenerateRequest req, CancellationToken ct) => timetables.GenerateAsync(req, ct);

    // ----- weeks, today and printouts -----

    [HttpGet("sections/{id:guid}/week"), HasPermission(P.TimetableRead)]
    public Task<WeekView> SectionWeek(Guid id, [FromQuery] DateOnly? date, CancellationToken ct) => views.SectionWeekAsync(id, date, ct);

    [HttpGet("sections/{id:guid}/pdf"), HasPermission(P.TimetableRead)]
    public async Task<IActionResult> SectionPdf(Guid id, [FromQuery] DateOnly? date, CancellationToken ct)
    {
        var (c, n) = await reports.SectionPdfAsync(id, date, ct);
        return File(c, Mime.Pdf, n);
    }

    /// <summary>A student's (or a parent's child's) section week.</summary>
    [HttpGet("students/{id:guid}/week"), HasPermission(P.TimetableRead)]
    public async Task<WeekView> StudentWeek(Guid id, [FromQuery] DateOnly? date, CancellationToken ct) =>
        await views.SectionWeekAsync(await access.SectionOfStudentAsync(id, ct), date, ct);

    [HttpGet("teachers/{id:guid}/week"), HasPermission(P.TimetableRead)]
    public Task<WeekView> TeacherWeek(Guid id, [FromQuery] DateOnly? date, CancellationToken ct) => views.TeacherWeekAsync(id, date, ct);

    [HttpGet("teachers/{id:guid}/pdf"), HasPermission(P.TimetableRead)]
    public async Task<IActionResult> TeacherPdf(Guid id, [FromQuery] DateOnly? date, CancellationToken ct)
    {
        var (c, n) = await reports.TeacherPdfAsync(id, date, ct);
        return File(c, Mime.Pdf, n);
    }

    /// <summary>The signed-in teacher's own week.</summary>
    [HttpGet("my/week"), HasPermission(P.TimetableRead)]
    public async Task<WeekView> MyWeek([FromQuery] DateOnly? date, CancellationToken ct) =>
        await views.TeacherWeekAsync(await access.TeacherIdAsync(ct) ?? throw new Application.Common.NotFoundException("Teacher"), date, ct);

    [HttpGet("my/pdf"), HasPermission(P.TimetableRead)]
    public async Task<IActionResult> MyPdf([FromQuery] DateOnly? date, CancellationToken ct)
    {
        var (c, n) = await reports.TeacherPdfAsync(await access.TeacherIdAsync(ct) ?? throw new Application.Common.NotFoundException("Teacher"), date, ct);
        return File(c, Mime.Pdf, n);
    }

    /// <summary>Today's periods for a student (studentId) or for the signed-in teacher.</summary>
    [HttpGet("today"), HasPermission(P.TimetableRead)]
    public Task<TodayView> Today([FromQuery] Guid? studentId, [FromQuery] DateOnly? date, CancellationToken ct) => views.TodayAsync(studentId, date, ct);

    // ----- reports -----

    [HttpGet("reports/teacher-load"), HasPermission(P.TimetableRead)]
    public Task<TeacherLoadReport> TeacherLoad([FromQuery] DateOnly? date, CancellationToken ct) => reports.TeacherLoadAsync(date, ct);

    [HttpGet("reports/teacher-load/export"), HasPermission(P.TimetableRead)]
    public async Task<IActionResult> TeacherLoadExport([FromQuery] DateOnly? date, CancellationToken ct)
    {
        var (c, n) = await reports.TeacherLoadExcelAsync(date, ct);
        return File(c, Mime.Xlsx, n);
    }

    [HttpGet("reports/coverage"), HasPermission(P.TimetableRead)]
    public Task<CoverageReport> Coverage([FromQuery] DateOnly? date, CancellationToken ct) => reports.CoverageAsync(date, ct);

    [HttpGet("reports/coverage/export"), HasPermission(P.TimetableRead)]
    public async Task<IActionResult> CoverageExport([FromQuery] DateOnly? date, CancellationToken ct)
    {
        var (c, n) = await reports.CoverageExcelAsync(date, ct);
        return File(c, Mime.Xlsx, n);
    }
}

/// <summary>Cover for absent teachers. Viewing the day needs timetable.read (staff); arranging cover needs timetable.manage.</summary>
[ApiController]
[Route("api/v1/timetable/substitutions")]
public class SubstitutionController(SubstitutionService subs) : ControllerBase
{
    [HttpGet, HasPermission(P.TimetableRead)]
    public Task<SubstitutionDay> Day([FromQuery] DateOnly? date, CancellationToken ct) => subs.DayViewAsync(date, ct);

    [HttpGet("free"), HasPermission(P.TimetableManage)]
    public Task<IReadOnlyList<FreeTeacher>> Free([FromQuery] Guid periodId, [FromQuery] DateOnly date, CancellationToken ct) => subs.FreeTeachersAsync(periodId, date, ct);

    [HttpGet("teacher-periods"), HasPermission(P.TimetableManage)]
    public Task<IReadOnlyList<CoverNeed>> TeacherPeriods([FromQuery] Guid teacherId, [FromQuery] DateOnly date, CancellationToken ct) => subs.TeacherPeriodsAsync(teacherId, date, ct);

    [HttpPost, HasPermission(P.TimetableManage)]
    public Task<SubstitutionDay> Assign(AssignSubstituteRequest req, CancellationToken ct) => subs.AssignAsync(req, ct);

    [HttpDelete("{id:guid}"), HasPermission(P.TimetableManage)]
    public Task<SubstitutionDay> Cancel(Guid id, CancellationToken ct) => subs.CancelAsync(id, ct);
}

/// <summary>Academic calendar with exams and (for a student) fee due dates, and the printable session calendar. Everyone in the school.</summary>
[ApiController]
[Route("api/v1/calendar/academic")]
[Authorize(Policies.SchoolMember)]   // Phase 16 pen-test fix: was missing (no data leaked: the tenant filters returned nothing)
public class AcademicCalendarController(AcademicCalendarService calendar) : ControllerBase
{
    [HttpGet]
    public Task<CalendarView> Feed([FromQuery] DateOnly from, [FromQuery] DateOnly to, [FromQuery] Guid? studentId, CancellationToken ct) =>
        calendar.FeedAsync(from, to, studentId, ct);

    [HttpGet("pdf")]
    public async Task<IActionResult> Pdf([FromQuery] Guid? sessionId, CancellationToken ct)
    {
        var (c, n) = await calendar.PdfAsync(sessionId, ct);
        return File(c, Mime.Pdf, n);
    }
}
