using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SchoolERP.API.Security;
using SchoolERP.Application.Common;
using SchoolERP.Application.Learning;
using P = SchoolERP.Domain.Authorization.PermissionCatalog.Codes;

namespace SchoolERP.API.Controllers;

file static class Xlsx
{
    public const string Mime = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
}

/// <summary>Homework and assignments. Visibility follows relationships (own classes, own children, own section).</summary>
[ApiController]
[Route("api/v1/homework")]
[HasPermission(P.HomeworkRead)]
public class HomeworkController(HomeworkService homework, SubmissionService submissions, HomeworkReportService reports) : ControllerBase
{
    /// <summary>Teachers and office: homework they can see, with submission counts.</summary>
    [HttpGet]
    public Task<PagedResult<HomeworkListItem>> List([FromQuery] Guid? sectionId, [FromQuery] Guid? subjectId, [FromQuery] bool mine = false,
        [FromQuery] DateOnly? from = null, [FromQuery] DateOnly? to = null, [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default) =>
        homework.ListAsync(sectionId, subjectId, mine, from, to, page, pageSize, ct);

    /// <summary>Students and parents: one student's homework. filter = pending | overdue | submitted | evaluated | all.</summary>
    [HttpGet("student")]
    public Task<PagedResult<HomeworkListItem>> ForStudent([FromQuery] Guid? studentId, [FromQuery] string? filter, [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20, CancellationToken ct = default) => homework.ForStudentAsync(studentId, filter, page, pageSize, ct);

    /// <summary>Subjects and sections the caller can set homework for.</summary>
    [HttpGet("targets")]
    public Task<IReadOnlyList<HomeworkTarget>> Targets(CancellationToken ct) => homework.TargetsAsync(ct);

    [HttpGet("{id:guid}")]
    public Task<HomeworkDetail> Get(Guid id, [FromQuery] Guid? studentId, CancellationToken ct) => homework.GetAsync(id, studentId, ct);

    [HttpPost, HasPermission(P.HomeworkManage)]
    public Task<HomeworkDetail> Create(SaveHomeworkRequest req, CancellationToken ct) => homework.CreateAsync(req, ct);

    [HttpPut("{id:guid}"), HasPermission(P.HomeworkManage)]
    public Task<HomeworkDetail> Update(Guid id, SaveHomeworkRequest req, CancellationToken ct) => homework.UpdateAsync(id, req, ct);

    [HttpDelete("{id:guid}"), HasPermission(P.HomeworkManage)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct) { await homework.DeleteAsync(id, ct); return NoContent(); }

    [HttpPost("{id:guid}/attachments"), HasPermission(P.HomeworkManage), RequestSizeLimit(6 * 1024 * 1024), Consumes("multipart/form-data")]
    public async Task<IReadOnlyList<FileRef>> AddAttachment(Guid id, IFormFile file, CancellationToken ct)
    {
        await using var s = file.OpenReadStream();
        return await homework.AddAttachmentAsync(id, s, file.FileName, file.ContentType, file.Length, ct);
    }

    [HttpDelete("{id:guid}/attachments/{fileId:guid}"), HasPermission(P.HomeworkManage)]
    public async Task<IActionResult> RemoveAttachment(Guid id, Guid fileId, CancellationToken ct) { await homework.RemoveAttachmentAsync(id, fileId, ct); return NoContent(); }

    // ----- submissions -----

    [HttpGet("{id:guid}/submissions")]
    public Task<IReadOnlyList<SubmissionView>> Submissions(Guid id, [FromQuery] Guid? sectionId, CancellationToken ct) => submissions.ListAsync(id, sectionId, ct);

    /// <summary>Submit (or resubmit) a student's work. The student or a linked parent.</summary>
    [HttpPost("{id:guid}/submission")]
    public Task<SubmissionView> Submit(Guid id, SubmitRequest req, CancellationToken ct) => submissions.SubmitAsync(id, req, ct);

    [HttpPost("{id:guid}/submission/files"), RequestSizeLimit(6 * 1024 * 1024), Consumes("multipart/form-data")]
    public async Task<SubmissionView> AddFile(Guid id, [FromForm] Guid studentId, IFormFile file, CancellationToken ct)
    {
        await using var s = file.OpenReadStream();
        return await submissions.AddFileAsync(id, studentId, s, file.FileName, file.ContentType, file.Length, ct);
    }

    [HttpDelete("{id:guid}/submission/files/{fileId:guid}")]
    public Task<SubmissionView> RemoveFile(Guid id, Guid fileId, [FromQuery] Guid studentId, CancellationToken ct) => submissions.RemoveFileAsync(id, studentId, fileId, ct);

    [HttpPost("{id:guid}/evaluate"), HasPermission(P.HomeworkManage)]
    public Task<SubmissionView> Evaluate(Guid id, EvaluateRequest req, CancellationToken ct) => submissions.EvaluateAsync(id, req, ct);

    [HttpPost("{id:guid}/notebook-check"), HasPermission(P.HomeworkManage)]
    public Task<IReadOnlyList<SubmissionView>> NotebookCheck(Guid id, NotebookCheckRequest req, CancellationToken ct) => submissions.NotebookCheckAsync(id, req, ct);

    // ----- reports -----

    [HttpGet("reports/section")]
    public Task<SectionHomeworkReport> SectionReport([FromQuery] Guid sectionId, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, CancellationToken ct) =>
        reports.SectionAsync(sectionId, from, to, ct);

    [HttpGet("reports/section/export")]
    public async Task<IActionResult> SectionExport([FromQuery] Guid sectionId, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, CancellationToken ct) =>
        File(await reports.SectionExcelAsync(sectionId, from, to, ct), Xlsx.Mime, "homework-completion.xlsx");

    [HttpGet("reports/summary")]
    public Task<HomeworkSummaryReport> Summary([FromQuery] DateOnly? from, [FromQuery] DateOnly? to, CancellationToken ct) => reports.SummaryAsync(from, to, ct);
}

/// <summary>Study material: syllabus, notes, worksheets, links.</summary>
[ApiController]
[Route("api/v1/materials")]
[Authorize(Policies.SchoolMember)]
public class MaterialsController(MaterialService materials) : ControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<MaterialItem>> List([FromQuery] Guid? classId, [FromQuery] Guid? subjectId, CancellationToken ct) => materials.ListAsync(classId, subjectId, ct);

    [HttpPost, HasPermission(P.HomeworkManage), RequestSizeLimit(6 * 1024 * 1024), Consumes("multipart/form-data")]
    public async Task<MaterialItem> Create([FromForm] SaveMaterialRequest req, IFormFile? file, CancellationToken ct)
    {
        if (file is null) return await materials.CreateAsync(req, null, null, null, 0, ct);
        await using var s = file.OpenReadStream();
        return await materials.CreateAsync(req, s, file.FileName, file.ContentType, file.Length, ct);
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct) { await materials.DeleteAsync(id, ct); return NoContent(); }
}
