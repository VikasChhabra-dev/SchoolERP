using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SchoolERP.API.Security;
using SchoolERP.Application.Exams;
using SchoolERP.Domain.Enums;
using P = SchoolERP.Domain.Authorization.PermissionCatalog.Codes;

namespace SchoolERP.API.Controllers;

file static class Xlsx
{
    public const string Mime = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
}

/// <summary>Examinations: setup, papers (date sheet), marks sheets, remarks, publishing, results and report cards.</summary>
[ApiController]
[Route("api/v1/exams")]
[HasPermission(P.ExamsRead)]
public class ExamsController(ExamSetupService setup, MarksService marks, ResultService results) : ControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<ExamListItem>> List([FromQuery] Guid? sessionId, CancellationToken ct) => setup.ListAsync(sessionId, ct);

    [HttpGet("types"), Authorize(Policies.SchoolMember)]
    public IReadOnlyList<string> Types() => ExamTypes.All;

    [HttpGet("{id:guid}")]
    public Task<ExamDetail> Get(Guid id, CancellationToken ct) => setup.GetAsync(id, ct);

    [HttpPost, HasPermission(P.ExamsManage)]
    public Task<ExamDetail> Create(SaveExamRequest req, CancellationToken ct) => setup.CreateAsync(req, ct);

    [HttpPut("{id:guid}"), HasPermission(P.ExamsManage)]
    public Task<ExamDetail> Update(Guid id, SaveExamRequest req, CancellationToken ct) => setup.UpdateAsync(id, req, ct);

    [HttpDelete("{id:guid}"), HasPermission(P.ExamsManage)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct) { await setup.DeleteAsync(id, ct); return NoContent(); }

    [HttpPost("{id:guid}/papers"), HasPermission(P.ExamsManage)]
    public Task<ExamDetail> AddPaper(Guid id, SavePaperRequest req, CancellationToken ct) => setup.AddPaperAsync(id, req, ct);

    /// <summary>Adds every subject of a class, one paper per school day.</summary>
    [HttpPost("{id:guid}/papers/class"), HasPermission(P.ExamsManage)]
    public Task<ExamDetail> AddClassPapers(Guid id, AddClassPapersRequest req, CancellationToken ct) => setup.AddClassPapersAsync(id, req, ct);

    [HttpPut("{id:guid}/papers/{paperId:guid}"), HasPermission(P.ExamsManage)]
    public Task<ExamDetail> UpdatePaper(Guid id, Guid paperId, SavePaperRequest req, CancellationToken ct) => setup.UpdatePaperAsync(id, paperId, req, ct);

    [HttpDelete("{id:guid}/papers/{paperId:guid}"), HasPermission(P.ExamsManage)]
    public Task<ExamDetail> DeletePaper(Guid id, Guid paperId, CancellationToken ct) => setup.DeletePaperAsync(id, paperId, ct);

    [HttpPost("{id:guid}/publish"), HasPermission(P.ResultsApprove)]
    public Task<ExamDetail> Publish(Guid id, CancellationToken ct) => setup.PublishAsync(id, ct);

    [HttpPost("{id:guid}/unpublish"), HasPermission(P.ResultsApprove)]
    public Task<ExamDetail> Unpublish(Guid id, UnpublishRequest req, CancellationToken ct) => setup.UnpublishAsync(id, req.Reason, ct);

    // ----- marks sheets -----

    /// <summary>Sheets the caller can enter or approve (unpublished exams this session).</summary>
    [HttpGet("sheets")]
    public Task<IReadOnlyList<SheetListItem>> Sheets([FromQuery] Guid? examId, [FromQuery] ResultStatus? status, CancellationToken ct) => marks.ListAsync(examId, status, ct);

    [HttpGet("papers/{paperId:guid}/sections/{sectionId:guid}")]
    public Task<MarksSheetView> Sheet(Guid paperId, Guid sectionId, CancellationToken ct) => marks.GetAsync(paperId, sectionId, ct);

    [HttpPut("papers/{paperId:guid}/sections/{sectionId:guid}")]
    public Task<MarksSheetView> SaveSheet(Guid paperId, Guid sectionId, SaveMarksRequest req, CancellationToken ct) => marks.SaveAsync(paperId, sectionId, req, ct);

    [HttpPost("papers/{paperId:guid}/sections/{sectionId:guid}/submit")]
    public Task<MarksSheetView> Submit(Guid paperId, Guid sectionId, CancellationToken ct) => marks.SubmitAsync(paperId, sectionId, ct);

    [HttpPost("papers/{paperId:guid}/sections/{sectionId:guid}/approve"), HasPermission(P.ResultsApprove)]
    public Task<MarksSheetView> Approve(Guid paperId, Guid sectionId, CancellationToken ct) => marks.ApproveAsync(paperId, sectionId, ct);

    [HttpPost("papers/{paperId:guid}/sections/{sectionId:guid}/return"), HasPermission(P.ResultsApprove)]
    public Task<MarksSheetView> Return(Guid paperId, Guid sectionId, ReturnSheetRequest req, CancellationToken ct) => marks.ReturnAsync(paperId, sectionId, req.Reason, ct);

    [HttpGet("{id:guid}/sections/{sectionId:guid}/remarks")]
    public Task<RemarksView> Remarks(Guid id, Guid sectionId, CancellationToken ct) => marks.RemarksAsync(id, sectionId, ct);

    [HttpPut("{id:guid}/sections/{sectionId:guid}/remarks")]
    public Task<RemarksView> SaveRemarks(Guid id, Guid sectionId, SaveRemarksRequest req, CancellationToken ct) => marks.SaveRemarksAsync(id, sectionId, req, ct);

    // ----- results -----

    [HttpGet("{id:guid}/classes/{classId:guid}/results")]
    public Task<ResultSheet> Results(Guid id, Guid classId, CancellationToken ct) => results.ResultSheetAsync(id, classId, ct);

    [HttpGet("{id:guid}/classes/{classId:guid}/results/export")]
    public async Task<IActionResult> ResultsExport(Guid id, Guid classId, CancellationToken ct)
    {
        var (content, name) = await results.ResultSheetExcelAsync(id, classId, ct);
        return File(content, Xlsx.Mime, name);
    }

    [HttpGet("{id:guid}/classes/{classId:guid}/analysis")]
    public Task<ExamAnalysis> Analysis(Guid id, Guid classId, CancellationToken ct) => results.AnalysisAsync(id, classId, ct);

    [HttpGet("{id:guid}/report-cards/{studentId:guid}")]
    public Task<ReportCardView> ReportCard(Guid id, Guid studentId, CancellationToken ct) => results.ReportCardAsync(id, studentId, ct);

    [HttpGet("{id:guid}/report-cards/{studentId:guid}/pdf")]
    public async Task<IActionResult> ReportCardPdf(Guid id, Guid studentId, CancellationToken ct)
    {
        var (content, name) = await results.ReportCardPdfAsync(id, studentId, ct);
        return File(content, "application/pdf", name);
    }

    /// <summary>Students and parents: date sheet, published results, weighted session percentage.</summary>
    [HttpGet("student")]
    public Task<StudentExams> ForStudent([FromQuery] Guid? studentId, CancellationToken ct) => results.ForStudentAsync(studentId, ct);
}
