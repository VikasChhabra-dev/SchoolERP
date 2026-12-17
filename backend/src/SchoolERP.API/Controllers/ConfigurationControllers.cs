using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SchoolERP.API.Security;
using SchoolERP.Application.Configuration;
using P = SchoolERP.Domain.Authorization.PermissionCatalog.Codes;

namespace SchoolERP.API.Controllers;

/// <summary>The signed-in user's school: profile, logo, timings, overview.</summary>
[ApiController]
[Route("api/v1/school")]
public class SchoolController(SchoolProfileService profile) : ControllerBase
{
    /// <summary>School profile (any member of the school, e.g. for app headers and receipts).</summary>
    [HttpGet, Authorize(Policies.SchoolMember)]
    public Task<SchoolProfile> Get(CancellationToken ct) => profile.GetAsync(ct);

    [HttpPut, HasPermission(P.SchoolManage)]
    public Task<SchoolProfile> Update(UpdateSchoolProfileRequest req, CancellationToken ct) => profile.UpdateAsync(req, ct);

    /// <summary>Upload the school logo (PNG, JPEG or WebP, max 2 MB).</summary>
    [HttpPost("logo"), HasPermission(P.SchoolManage), RequestSizeLimit(3 * 1024 * 1024), Consumes("multipart/form-data")]
    public async Task<SchoolProfile> UploadLogo(IFormFile file, CancellationToken ct)
    {
        await using var stream = file.OpenReadStream();
        return await profile.SetLogoAsync(stream, file.FileName, file.ContentType, file.Length, ct);
    }

    /// <summary>Configuration counts for the admin dashboard and setup checklist.</summary>
    [HttpGet("overview"), HasPermission(P.SchoolRead)]
    public Task<SchoolOverview> Overview(CancellationToken ct) => profile.OverviewAsync(ct);

    [HttpGet("timings"), Authorize(Policies.SchoolMember)]
    public Task<SchoolTimings> GetTimings(CancellationToken ct) => profile.GetTimingsAsync(ct);

    [HttpPut("timings"), HasPermission(P.SchoolManage)]
    public Task<SchoolTimings> SaveTimings(SchoolTimings req, CancellationToken ct) => profile.SaveTimingsAsync(req, ct);
}

/// <summary>Files of the current school (authorised download; no public URLs).</summary>
[ApiController]
[Route("api/v1/files")]
public class FilesController(FileService files, SchoolERP.Application.Common.StudentAccessService access) : ControllerBase
{
    [HttpGet("{id:guid}"), Authorize(Policies.SchoolMember)]
    public async Task<IActionResult> Download(Guid id, CancellationToken ct)
    {
        var f = await files.OpenAsync(id, access, ct);
        Response.Headers.CacheControl = "private, max-age=300";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(f.Content, f.ContentType, f.FileName);
    }
}

[ApiController]
[Route("api/v1/branches")]
public class BranchesController(BranchService branches) : ControllerBase
{
    [HttpGet, Authorize(Policies.SchoolMember)]
    public Task<IReadOnlyList<BranchItem>> List(CancellationToken ct) => branches.ListAsync(ct);

    [HttpPost, HasPermission(P.SchoolManage)]
    public async Task<ActionResult<BranchItem>> Create(SaveBranchRequest req, CancellationToken ct)
    {
        var b = await branches.CreateAsync(req, ct);
        return Created($"/api/v1/branches/{b.Id}", b);
    }

    [HttpPut("{id:guid}"), HasPermission(P.SchoolManage)]
    public Task<BranchItem> Update(Guid id, SaveBranchRequest req, CancellationToken ct) => branches.UpdateAsync(id, req, ct);

    [HttpDelete("{id:guid}"), HasPermission(P.SchoolManage)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct) { await branches.DeleteAsync(id, ct); return NoContent(); }
}

[ApiController]
[Route("api/v1/academic-sessions")]
public class AcademicSessionsController(AcademicSessionService sessions) : ControllerBase
{
    [HttpGet, Authorize(Policies.SchoolMember)]
    public Task<IReadOnlyList<AcademicSessionItem>> List(CancellationToken ct) => sessions.ListAsync(ct);

    [HttpGet("{id:guid}"), Authorize(Policies.SchoolMember)]
    public Task<AcademicSessionItem> Get(Guid id, CancellationToken ct) => sessions.GetAsync(id, ct);

    /// <summary>Create a session. The first session of a school becomes current automatically.</summary>
    [HttpPost, HasPermission(P.SchoolManage)]
    public async Task<ActionResult<AcademicSessionItem>> Create(SaveAcademicSessionRequest req, CancellationToken ct)
    {
        var s = await sessions.CreateAsync(req, ct);
        return Created($"/api/v1/academic-sessions/{s.Id}", s);
    }

    [HttpPut("{id:guid}"), HasPermission(P.SchoolManage)]
    public Task<AcademicSessionItem> Update(Guid id, SaveAcademicSessionRequest req, CancellationToken ct) => sessions.UpdateAsync(id, req, ct);

    [HttpPost("{id:guid}/set-current"), HasPermission(P.SchoolManage)]
    public Task<AcademicSessionItem> SetCurrent(Guid id, CancellationToken ct) => sessions.SetCurrentAsync(id, ct);

    /// <summary>Lock a finished session so its data becomes read-only.</summary>
    [HttpPost("{id:guid}/lock"), HasPermission(P.SchoolManage)]
    public Task<AcademicSessionItem> Lock(Guid id, CancellationToken ct) => sessions.SetLockedAsync(id, true, ct);

    [HttpPost("{id:guid}/unlock"), HasPermission(P.SchoolManage)]
    public Task<AcademicSessionItem> Unlock(Guid id, CancellationToken ct) => sessions.SetLockedAsync(id, false, ct);

    /// <summary>Copy sections and class subjects from an earlier session into this one.</summary>
    [HttpPost("{id:guid}/copy-structure"), HasPermission(P.AcademicsManage)]
    public Task<CopyStructureResult> CopyStructure(Guid id, CopyStructureRequest req, CancellationToken ct) => sessions.CopyStructureAsync(id, req, ct);

    [HttpDelete("{id:guid}"), HasPermission(P.SchoolManage)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct) { await sessions.DeleteAsync(id, ct); return NoContent(); }
}

[ApiController]
[Route("api/v1/classes")]
public class ClassesController(ClassService classes) : ControllerBase
{
    /// <summary>Classes with their sections for a session (default: current session).</summary>
    [HttpGet, HasPermission(P.AcademicsRead)]
    public Task<IReadOnlyList<ClassItem>> List([FromQuery] Guid? sessionId, CancellationToken ct) => classes.ListAsync(sessionId, ct);

    [HttpPost, HasPermission(P.AcademicsManage)]
    public async Task<ActionResult<ClassItem>> Create(SaveClassRequest req, CancellationToken ct)
    {
        var c = await classes.CreateAsync(req, ct);
        return Created($"/api/v1/classes/{c.Id}", c);
    }

    [HttpPut("{id:guid}"), HasPermission(P.AcademicsManage)]
    public Task<ClassItem> Update(Guid id, SaveClassRequest req, CancellationToken ct) => classes.UpdateAsync(id, req, ct);

    [HttpDelete("{id:guid}"), HasPermission(P.AcademicsManage)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct) { await classes.DeleteAsync(id, ct); return NoContent(); }

    [HttpGet("{id:guid}/subjects"), HasPermission(P.AcademicsRead)]
    public Task<IReadOnlyList<ClassSubjectItem>> Subjects(Guid id, [FromQuery] Guid sessionId, CancellationToken ct) =>
        classes.GetSubjectsAsync(id, sessionId, ct);

    /// <summary>Replace the subjects taught in a class for a session.</summary>
    [HttpPut("{id:guid}/subjects"), HasPermission(P.AcademicsManage)]
    public Task<IReadOnlyList<ClassSubjectItem>> SetSubjects(Guid id, SetClassSubjectsRequest req, CancellationToken ct) =>
        classes.SetSubjectsAsync(id, req, ct);
}

[ApiController]
[Route("api/v1/sections")]
public class SectionsController(ClassService classes) : ControllerBase
{
    [HttpPost, HasPermission(P.AcademicsManage)]
    public async Task<ActionResult<SectionItem>> Create(SaveSectionRequest req, CancellationToken ct)
    {
        var s = await classes.CreateSectionAsync(req, ct);
        return Created($"/api/v1/sections/{s.Id}", s);
    }

    [HttpPut("{id:guid}"), HasPermission(P.AcademicsManage)]
    public Task<SectionItem> Update(Guid id, SaveSectionRequest req, CancellationToken ct) => classes.UpdateSectionAsync(id, req, ct);

    [HttpDelete("{id:guid}"), HasPermission(P.AcademicsManage)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct) { await classes.DeleteSectionAsync(id, ct); return NoContent(); }
}

[ApiController]
[Route("api/v1/subjects")]
public class SubjectsController(SubjectService subjects) : ControllerBase
{
    [HttpGet, HasPermission(P.AcademicsRead)]
    public Task<IReadOnlyList<SubjectItem>> List(CancellationToken ct) => subjects.ListAsync(ct);

    [HttpPost, HasPermission(P.AcademicsManage)]
    public async Task<ActionResult<SubjectItem>> Create(SaveSubjectRequest req, CancellationToken ct)
    {
        var s = await subjects.CreateAsync(req, ct);
        return Created($"/api/v1/subjects/{s.Id}", s);
    }

    [HttpPut("{id:guid}"), HasPermission(P.AcademicsManage)]
    public Task<SubjectItem> Update(Guid id, SaveSubjectRequest req, CancellationToken ct) => subjects.UpdateAsync(id, req, ct);

    [HttpDelete("{id:guid}"), HasPermission(P.AcademicsManage)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct) { await subjects.DeleteAsync(id, ct); return NoContent(); }
}

[ApiController]
[Route("api/v1/calendar")]
public class CalendarController(CalendarService calendar) : ControllerBase
{
    /// <summary>Holidays and events between two dates (school-local), with the working-day count.</summary>
    [HttpGet, Authorize(Policies.SchoolMember)]
    public Task<CalendarView> Get([FromQuery] DateOnly from, [FromQuery] DateOnly to, CancellationToken ct) =>
        calendar.GetCalendarAsync(from, to, ct);

    [HttpGet("holidays"), Authorize(Policies.SchoolMember)]
    public Task<IReadOnlyList<HolidayItem>> Holidays([FromQuery] Guid? sessionId, CancellationToken ct) => calendar.ListHolidaysAsync(sessionId, ct);

    [HttpPost("holidays"), HasPermission(P.SchoolManage)]
    public async Task<ActionResult<HolidayItem>> CreateHoliday(SaveHolidayRequest req, CancellationToken ct)
    {
        var h = await calendar.CreateHolidayAsync(req, ct);
        return Created($"/api/v1/calendar/holidays/{h.Id}", h);
    }

    [HttpPut("holidays/{id:guid}"), HasPermission(P.SchoolManage)]
    public Task<HolidayItem> UpdateHoliday(Guid id, SaveHolidayRequest req, CancellationToken ct) => calendar.UpdateHolidayAsync(id, req, ct);

    [HttpDelete("holidays/{id:guid}"), HasPermission(P.SchoolManage)]
    public async Task<IActionResult> DeleteHoliday(Guid id, CancellationToken ct) { await calendar.DeleteHolidayAsync(id, ct); return NoContent(); }

    [HttpGet("events"), Authorize(Policies.SchoolMember)]
    public Task<IReadOnlyList<EventItem>> Events([FromQuery] DateTime? from, [FromQuery] DateTime? to, CancellationToken ct) =>
        calendar.ListEventsAsync(from, to, ct);

    [HttpPost("events"), HasPermission(P.SchoolManage)]
    public async Task<ActionResult<EventItem>> CreateEvent(SaveEventRequest req, CancellationToken ct)
    {
        var e = await calendar.CreateEventAsync(req, ct);
        return Created($"/api/v1/calendar/events/{e.Id}", e);
    }

    [HttpPut("events/{id:guid}"), HasPermission(P.SchoolManage)]
    public Task<EventItem> UpdateEvent(Guid id, SaveEventRequest req, CancellationToken ct) => calendar.UpdateEventAsync(id, req, ct);

    [HttpDelete("events/{id:guid}"), HasPermission(P.SchoolManage)]
    public async Task<IActionResult> DeleteEvent(Guid id, CancellationToken ct) { await calendar.DeleteEventAsync(id, ct); return NoContent(); }
}

[ApiController]
[Route("api/v1/grading")]
public class GradingController(GradingService grading) : ControllerBase
{
    [HttpGet("presets"), Authorize(Policies.SchoolMember)]
    public IReadOnlyList<GradePreset> Presets() => grading.Presets();

    [HttpGet, Authorize(Policies.SchoolMember)]
    public Task<IReadOnlyList<GradeConfigItem>> List(CancellationToken ct) => grading.ListAsync(ct);

    [HttpGet("{id:guid}"), Authorize(Policies.SchoolMember)]
    public Task<GradeConfigItem> Get(Guid id, CancellationToken ct) => grading.GetAsync(id, ct);

    [HttpPost, HasPermission(P.SchoolManage)]
    public async Task<ActionResult<GradeConfigItem>> Create(SaveGradeConfigRequest req, CancellationToken ct)
    {
        var g = await grading.CreateAsync(req, ct);
        return Created($"/api/v1/grading/{g.Id}", g);
    }

    [HttpPost("from-preset/{key}"), HasPermission(P.SchoolManage)]
    public async Task<ActionResult<GradeConfigItem>> FromPreset(string key, CancellationToken ct)
    {
        var g = await grading.CreateFromPresetAsync(key, ct);
        return Created($"/api/v1/grading/{g.Id}", g);
    }

    [HttpPut("{id:guid}"), HasPermission(P.SchoolManage)]
    public Task<GradeConfigItem> Update(Guid id, SaveGradeConfigRequest req, CancellationToken ct) => grading.UpdateAsync(id, req, ct);

    [HttpDelete("{id:guid}"), HasPermission(P.SchoolManage)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct) { await grading.DeleteAsync(id, ct); return NoContent(); }

    /// <summary>Which grade a percentage gets on this scale (for checking a scale before using it).</summary>
    [HttpGet("{id:guid}/preview"), Authorize(Policies.SchoolMember)]
    public Task<GradeResult> Preview(Guid id, [FromQuery] decimal percent, CancellationToken ct) => grading.PreviewAsync(id, percent, ct);
}
