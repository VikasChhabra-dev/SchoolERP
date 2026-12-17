using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SchoolERP.API.Security;
using SchoolERP.Application.Common;
using SchoolERP.Application.People;
using SchoolERP.Domain.Enums;
using P = SchoolERP.Domain.Authorization.PermissionCatalog.Codes;

namespace SchoolERP.API.Controllers;

file static class Xlsx
{
    public const string Mime = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
}

/// <summary>Students. Reads are limited to the caller's scope (parents: own children; teachers: own sections).</summary>
[ApiController]
[Route("api/v1/students")]
public class StudentsController(StudentService students, StudentImportService import) : ControllerBase
{
    [HttpGet, HasPermission(P.StudentsRead)]
    public Task<PagedResult<StudentListItem>> List([FromQuery] StudentListQuery q, CancellationToken ct) => students.ListAsync(q, ct);

    [HttpGet("{id:guid}"), Authorize(Policies.SchoolMember)]
    public Task<StudentDetail> Get(Guid id, CancellationToken ct) => students.GetAsync(id, ct);

    /// <summary>Admit a student into a section, linking or creating parents (matched by mobile, so siblings share a parent).</summary>
    [HttpPost, HasPermission(P.StudentsManage)]
    public async Task<ActionResult<AdmitStudentResult>> Admit(AdmitStudentRequest req, CancellationToken ct)
    {
        var r = await students.AdmitAsync(req, ct);
        return Created($"/api/v1/students/{r.Student.Id}", r);
    }

    [HttpPut("{id:guid}"), HasPermission(P.StudentsManage)]
    public Task<StudentDetail> Update(Guid id, UpdateStudentRequest req, CancellationToken ct) => students.UpdateAsync(id, req, ct);

    [HttpPost("{id:guid}/change-section"), HasPermission(P.StudentsManage)]
    public Task<StudentDetail> ChangeSection(Guid id, ChangeSectionRequest req, CancellationToken ct) => students.ChangeSectionAsync(id, req, ct);

    /// <summary>Student leaves for another school; optionally issues a numbered transfer certificate.</summary>
    [HttpPost("{id:guid}/transfer"), HasPermission(P.StudentsManage)]
    public Task<StudentDetail> Transfer(Guid id, TransferStudentRequest req, CancellationToken ct) => students.TransferAsync(id, req, ct);

    [HttpPost("{id:guid}/withdraw"), HasPermission(P.StudentsManage)]
    public Task<StudentDetail> Withdraw(Guid id, WithdrawStudentRequest req, CancellationToken ct) => students.WithdrawAsync(id, req, ct);

    /// <summary>Year-end promotion of a section: promote, detain or graduate each student.</summary>
    [HttpPost("promote"), HasPermission(P.StudentsManage)]
    public Task<PromoteResult> Promote(PromoteRequest req, CancellationToken ct) => students.PromoteAsync(req, ct);

    [HttpPost("{id:guid}/photo"), HasPermission(P.StudentsManage), RequestSizeLimit(3 * 1024 * 1024), Consumes("multipart/form-data")]
    public async Task<StudentDetail> Photo(Guid id, IFormFile file, CancellationToken ct)
    {
        await using var s = file.OpenReadStream();
        return await students.SetPhotoAsync(id, s, file.FileName, file.ContentType, file.Length, ct);
    }

    [HttpPost("{id:guid}/documents"), HasPermission(P.StudentsManage), RequestSizeLimit(6 * 1024 * 1024), Consumes("multipart/form-data")]
    public async Task<DocumentItem> AddDocument(Guid id, [FromForm] string documentType, IFormFile file, CancellationToken ct)
    {
        await using var s = file.OpenReadStream();
        return await students.AddDocumentAsync(id, documentType, s, file.FileName, file.ContentType, file.Length, ct);
    }

    [HttpPost("{id:guid}/documents/{documentId:guid}/verify"), HasPermission(P.StudentsManage)]
    public async Task<IActionResult> VerifyDocument(Guid id, Guid documentId, [FromQuery] bool verified, CancellationToken ct)
    {
        await students.SetDocumentVerifiedAsync(id, documentId, verified, ct);
        return NoContent();
    }

    [HttpDelete("{id:guid}/documents/{documentId:guid}"), HasPermission(P.StudentsManage)]
    public async Task<IActionResult> DeleteDocument(Guid id, Guid documentId, CancellationToken ct)
    {
        await students.DeleteDocumentAsync(id, documentId, ct);
        return NoContent();
    }

    [HttpGet("document-types"), Authorize(Policies.SchoolMember)]
    public IReadOnlyList<string> DocumentTypes() => Validation.StudentDocumentTypes;

    /// <summary>Create the student's app login. Students sign in with their admission number.</summary>
    [HttpPost("{id:guid}/login"), HasPermission(P.UsersManage)]
    public Task<CreateLoginResult> CreateLogin(Guid id, CreateLoginRequest req, CancellationToken ct) => students.CreateLoginAsync(id, req, ct);

    [HttpGet("{id:guid}/id-card"), Authorize(Policies.SchoolMember)]   // scoped: a parent/student gets their own card
    public Task<IdCard> IdCard(Guid id, CancellationToken ct) => students.IdCardAsync(id, ct);

    /// <summary>Check a scanned ID-card QR code.</summary>
    [HttpGet("verify-card"), Authorize(Policies.SchoolMember)]
    public Task<CardVerification> VerifyCard([FromQuery] string token, CancellationToken ct) => students.VerifyCardAsync(token, ct);

    [HttpGet("export"), HasPermission(P.StudentsRead)]
    public async Task<IActionResult> Export([FromQuery] StudentListQuery q, CancellationToken ct) =>
        File(await import.ExportAsync(q, ct), Xlsx.Mime, $"students-{DateTime.UtcNow:yyyyMMdd}.xlsx");

    [HttpGet("import/template"), HasPermission(P.StudentsManage)]
    public async Task<IActionResult> ImportTemplate(CancellationToken ct) =>
        File(await import.TemplateAsync(ct), Xlsx.Mime, "student-import-template.xlsx");

    /// <summary>Validate (commit=false) or import (commit=true) an .xlsx of students. Nothing is saved unless every row is valid.</summary>
    [HttpPost("import"), HasPermission(P.StudentsManage), RequestSizeLimit(10 * 1024 * 1024), Consumes("multipart/form-data")]
    public async Task<ImportResult> Import(IFormFile file, [FromQuery] bool commit, CancellationToken ct)
    {
        await using var s = file.OpenReadStream();
        return await import.ImportAsync(s, commit, ct);
    }
}

[ApiController]
[Route("api/v1/sections")]
public class SectionPeopleController(StudentService students, EmployeeService employees) : ControllerBase
{
    [HttpPost("{id:guid}/roll-numbers"), HasPermission(P.StudentsManage)]
    public Task<RollNumberResult> RollNumbers(Guid id, RollNumberRequest req, CancellationToken ct) => students.GenerateRollNumbersAsync(id, req, ct);

    [HttpPut("{id:guid}/class-teacher"), HasPermission(P.AcademicsManage)]
    public async Task<IActionResult> ClassTeacher(Guid id, SetClassTeacherRequest req, CancellationToken ct)
    {
        await employees.SetClassTeacherAsync(id, req, ct);
        return NoContent();
    }
}

[ApiController]
[Route("api/v1/parents")]
public class ParentsController(ParentService parents) : ControllerBase
{
    [HttpGet, HasPermission(P.ParentsRead)]
    public Task<PagedResult<ParentListItem>> List([FromQuery] PageQuery q, CancellationToken ct) => parents.ListAsync(q, ct);

    [HttpGet("{id:guid}"), HasPermission(P.ParentsRead)]
    public Task<ParentDetail> Get(Guid id, CancellationToken ct) => parents.GetAsync(id, ct);

    [HttpPost, HasPermission(P.ParentsManage)]
    public async Task<ActionResult<ParentDetail>> Create(SaveParentRequest req, CancellationToken ct)
    {
        var p = await parents.CreateAsync(req, ct);
        return Created($"/api/v1/parents/{p.Id}", p);
    }

    [HttpPut("{id:guid}"), HasPermission(P.ParentsManage)]
    public Task<ParentDetail> Update(Guid id, SaveParentRequest req, CancellationToken ct) => parents.UpdateAsync(id, req, ct);

    [HttpPost("{id:guid}/children"), HasPermission(P.ParentsManage)]
    public Task<ParentDetail> LinkChild(Guid id, LinkChildRequest req, CancellationToken ct) => parents.LinkChildAsync(id, req, ct);

    [HttpDelete("{id:guid}/children/{studentId:guid}"), HasPermission(P.ParentsManage)]
    public Task<ParentDetail> UnlinkChild(Guid id, Guid studentId, CancellationToken ct) => parents.UnlinkChildAsync(id, studentId, ct);

    /// <summary>Create the parent app login; the parent activates it with an OTP sent to their mobile.</summary>
    [HttpPost("{id:guid}/login"), HasPermission(P.UsersManage)]
    public Task<CreateLoginResult> CreateLogin(Guid id, CreateLoginRequest req, CancellationToken ct) => parents.CreateLoginAsync(id, req, ct);
}

/// <summary>Teachers and staff: /api/v1/employees/teacher/... and /api/v1/employees/staff/...</summary>
[ApiController]
[Route("api/v1/employees")]
public class EmployeesController(EmployeeService employees) : ControllerBase
{
    [HttpGet, HasPermission(P.EmployeesRead)]
    public Task<PagedResult<EmployeeListItem>> List([FromQuery] EmployeeListQuery q, CancellationToken ct) => employees.ListAsync(q, ct);

    [HttpGet("{type}/{id:guid}"), HasPermission(P.EmployeesRead)]
    public Task<EmployeeDetail> Get(EmployeeType type, Guid id, CancellationToken ct) => employees.GetAsync(type, id, ct);

    [HttpPost("{type}"), HasPermission(P.EmployeesManage)]
    public async Task<ActionResult<EmployeeDetail>> Create(EmployeeType type, SaveEmployeeRequest req, CancellationToken ct)
    {
        var e = await employees.CreateAsync(type, req, ct);
        return Created($"/api/v1/employees/{type}/{e.Id}", e);
    }

    [HttpPut("{type}/{id:guid}"), HasPermission(P.EmployeesManage)]
    public Task<EmployeeDetail> Update(EmployeeType type, Guid id, SaveEmployeeRequest req, CancellationToken ct) => employees.UpdateAsync(type, id, req, ct);

    [HttpPost("{type}/{id:guid}/relieve"), HasPermission(P.EmployeesManage)]
    public Task<EmployeeDetail> Relieve(EmployeeType type, Guid id, RelieveEmployeeRequest req, CancellationToken ct) => employees.RelieveAsync(type, id, req, ct);

    [HttpPost("{type}/{id:guid}/rejoin"), HasPermission(P.EmployeesManage)]
    public Task<EmployeeDetail> Rejoin(EmployeeType type, Guid id, CancellationToken ct) => employees.RejoinAsync(type, id, ct);

    [HttpPost("{type}/{id:guid}/photo"), HasPermission(P.EmployeesManage), RequestSizeLimit(3 * 1024 * 1024), Consumes("multipart/form-data")]
    public async Task<EmployeeDetail> Photo(EmployeeType type, Guid id, IFormFile file, CancellationToken ct)
    {
        await using var s = file.OpenReadStream();
        return await employees.SetPhotoAsync(type, id, s, file.FileName, file.ContentType, file.Length, ct);
    }

    [HttpPost("{type}/{id:guid}/documents"), HasPermission(P.EmployeesManage), RequestSizeLimit(6 * 1024 * 1024), Consumes("multipart/form-data")]
    public async Task<DocumentItem> AddDocument(EmployeeType type, Guid id, [FromForm] string documentType, IFormFile file, CancellationToken ct)
    {
        await using var s = file.OpenReadStream();
        return await employees.AddDocumentAsync(type, id, documentType, s, file.FileName, file.ContentType, file.Length, ct);
    }

    [HttpDelete("{type}/{id:guid}/documents/{documentId:guid}"), HasPermission(P.EmployeesManage)]
    public async Task<IActionResult> DeleteDocument(EmployeeType type, Guid id, Guid documentId, CancellationToken ct)
    {
        await employees.DeleteDocumentAsync(type, id, documentId, ct);
        return NoContent();
    }

    [HttpGet("document-types"), HasPermission(P.EmployeesRead)]
    public IReadOnlyList<string> DocumentTypes() => Validation.EmployeeDocumentTypes;

    /// <summary>Teachers get the Teacher role; staff need roleId (e.g. Cashier, Librarian).</summary>
    [HttpPost("{type}/{id:guid}/login"), HasPermission(P.UsersManage)]
    public Task<CreateLoginResult> CreateLogin(EmployeeType type, Guid id, CreateLoginRequest req, CancellationToken ct) =>
        employees.CreateLoginAsync(type, id, req, ct);
}

/// <summary>Which teacher teaches which subject in which section.</summary>
[ApiController]
[Route("api/v1/teacher-assignments")]
public class TeacherAssignmentsController(EmployeeService employees) : ControllerBase
{
    [HttpGet, HasPermission(P.AcademicsRead)]
    public Task<IReadOnlyList<AssignmentItem>> List([FromQuery] Guid? sessionId, [FromQuery] Guid? sectionId, [FromQuery] Guid? teacherId, CancellationToken ct) =>
        employees.ListAssignmentsAsync(sessionId, sectionId, teacherId, ct);

    [HttpPost, HasPermission(P.AcademicsManage)]
    public async Task<ActionResult<AssignmentItem>> Create(CreateAssignmentRequest req, CancellationToken ct)
    {
        var a = await employees.CreateAssignmentAsync(req, ct);
        return Created($"/api/v1/teacher-assignments/{a.Id}", a);
    }

    [HttpDelete("{id:guid}"), HasPermission(P.AcademicsManage)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct) { await employees.DeleteAssignmentAsync(id, ct); return NoContent(); }
}

[ApiController]
[Route("api/v1/numbering")]
public class NumberingController(NumberingService numbering) : ControllerBase
{
    [HttpGet, HasPermission(P.SchoolRead)]
    public Task<NumberingSettings> Get(CancellationToken ct) => numbering.GetSettingsAsync(ct);

    [HttpPut, HasPermission(P.SchoolManage)]
    public Task<NumberingSettings> Save(NumberingSettings req, CancellationToken ct) => numbering.SaveSettingsAsync(req, ct);
}
