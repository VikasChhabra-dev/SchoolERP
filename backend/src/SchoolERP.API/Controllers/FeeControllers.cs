using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SchoolERP.API.Security;
using SchoolERP.Application.Common;
using SchoolERP.Application.Fees;
using SchoolERP.Application.Payroll;
using SchoolERP.Domain.Enums;
using P = SchoolERP.Domain.Authorization.PermissionCatalog.Codes;

namespace SchoolERP.API.Controllers;

file static class Xlsx
{
    public const string Mime = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
}

/// <summary>Fee setup: settings, heads, late-fee rules, discount templates and structures. Reads need fees.read; writes fees.configure.</summary>
[ApiController]
[Route("api/v1/fees")]
public class FeeSetupController(FeeSetupService setup) : ControllerBase
{
    [HttpGet("settings"), HasPermission(P.FeesRead)]
    public Task<FeeSettings> Settings(CancellationToken ct) => setup.GetSettingsAsync(ct);

    [HttpPut("settings"), HasPermission(P.FeesConfigure)]
    public Task<FeeSettings> SaveSettings(FeeSettings req, CancellationToken ct) => setup.SaveSettingsAsync(req, ct);

    [HttpGet("heads"), HasPermission(P.FeesRead)]
    public Task<IReadOnlyList<FeeHeadView>> Heads(CancellationToken ct) => setup.HeadsAsync(ct);

    [HttpPost("heads"), HasPermission(P.FeesConfigure)]
    public Task<FeeHeadView> AddHead(SaveFeeHeadRequest req, CancellationToken ct) => setup.SaveHeadAsync(null, req, ct);

    [HttpPut("heads/{id:guid}"), HasPermission(P.FeesConfigure)]
    public Task<FeeHeadView> UpdateHead(Guid id, SaveFeeHeadRequest req, CancellationToken ct) => setup.SaveHeadAsync(id, req, ct);

    [HttpDelete("heads/{id:guid}"), HasPermission(P.FeesConfigure)]
    public async Task<IActionResult> DeleteHead(Guid id, CancellationToken ct) { await setup.DeleteHeadAsync(id, ct); return NoContent(); }

    [HttpGet("late-fee-rules"), HasPermission(P.FeesRead)]
    public Task<IReadOnlyList<LateFeeRuleView>> Rules(CancellationToken ct) => setup.RulesAsync(ct);

    [HttpPost("late-fee-rules"), HasPermission(P.FeesConfigure)]
    public Task<LateFeeRuleView> AddRule(SaveLateFeeRuleRequest req, CancellationToken ct) => setup.SaveRuleAsync(null, req, ct);

    [HttpPut("late-fee-rules/{id:guid}"), HasPermission(P.FeesConfigure)]
    public Task<LateFeeRuleView> UpdateRule(Guid id, SaveLateFeeRuleRequest req, CancellationToken ct) => setup.SaveRuleAsync(id, req, ct);

    [HttpDelete("late-fee-rules/{id:guid}"), HasPermission(P.FeesConfigure)]
    public async Task<IActionResult> DeleteRule(Guid id, CancellationToken ct) { await setup.DeleteRuleAsync(id, ct); return NoContent(); }

    [HttpGet("discounts"), HasPermission(P.FeesRead)]
    public Task<IReadOnlyList<DiscountView>> Discounts(CancellationToken ct) => setup.DiscountsAsync(ct);

    [HttpPost("discounts"), HasPermission(P.FeesConfigure)]
    public Task<DiscountView> AddDiscount(SaveDiscountRequest req, CancellationToken ct) => setup.SaveDiscountAsync(null, req, ct);

    [HttpPut("discounts/{id:guid}"), HasPermission(P.FeesConfigure)]
    public Task<DiscountView> UpdateDiscount(Guid id, SaveDiscountRequest req, CancellationToken ct) => setup.SaveDiscountAsync(id, req, ct);

    [HttpDelete("discounts/{id:guid}"), HasPermission(P.FeesConfigure)]
    public async Task<IActionResult> DeleteDiscount(Guid id, CancellationToken ct) { await setup.DeleteDiscountAsync(id, ct); return NoContent(); }

    [HttpGet("structures"), HasPermission(P.FeesRead)]
    public Task<IReadOnlyList<StructureListItem>> Structures([FromQuery] Guid? sessionId, CancellationToken ct) => setup.StructuresAsync(sessionId, ct);

    [HttpGet("structures/{id:guid}"), HasPermission(P.FeesRead)]
    public Task<StructureDetail> Structure(Guid id, CancellationToken ct) => setup.StructureAsync(id, ct);

    [HttpPost("structures"), HasPermission(P.FeesConfigure)]
    public Task<StructureDetail> AddStructure(SaveStructureRequest req, CancellationToken ct) => setup.SaveStructureAsync(null, req, ct);

    [HttpPut("structures/{id:guid}"), HasPermission(P.FeesConfigure)]
    public Task<StructureDetail> UpdateStructure(Guid id, SaveStructureRequest req, CancellationToken ct) => setup.SaveStructureAsync(id, req, ct);

    [HttpDelete("structures/{id:guid}"), HasPermission(P.FeesConfigure)]
    public async Task<IActionResult> DeleteStructure(Guid id, CancellationToken ct) { await setup.DeleteStructureAsync(id, ct); return NoContent(); }

    [HttpPost("structures/{id:guid}/active"), HasPermission(P.FeesConfigure)]
    public Task<StructureDetail> SetActive(Guid id, [FromQuery] bool value, CancellationToken ct) => setup.SetActiveAsync(id, value, ct);

    [HttpPost("structures/{id:guid}/copy"), HasPermission(P.FeesConfigure)]
    public Task<CopyResult> Copy(Guid id, CopyStructureRequest req, CancellationToken ct) => setup.CopyStructureAsync(id, req, ct);

    /// <summary>Puts the class's students on this structure and creates or updates their dues (repeatable).</summary>
    [HttpPost("structures/{id:guid}/generate"), HasPermission(P.FeesConfigure)]
    public Task<GenerateResult> Generate(Guid id, CancellationToken ct) => setup.GenerateAsync(id, ct);
}

/// <summary>Student fee accounts. Office staff see everyone; parents and students only their own (checked in the service).</summary>
[ApiController]
[Route("api/v1/fees")]
[Authorize(Policies.SchoolMember)]
public class StudentFeesController(StudentFeeService accounts, CollectionService collection, SettlementService settlement) : ControllerBase
{
    [HttpGet("students/{id:guid}")]
    public Task<StudentFeeAccount> Account(Guid id, CancellationToken ct) => accounts.AccountAsync(id, ct);

    [HttpGet("students/{id:guid}/ledger")]
    public Task<IReadOnlyList<LedgerRow>> Ledger(Guid id, CancellationToken ct) => accounts.LedgerAsync(id, ct);

    [HttpPost("students/{id:guid}/late-fees/refresh"), HasPermission(P.FeesCollect)]
    public async Task<StudentFeeAccount> RefreshLateFees(Guid id, CancellationToken ct) { await accounts.RefreshLateFeesAsync(id, ct); return await accounts.AccountAsync(id, ct); }

    [HttpPut("students/{id:guid}/optional-heads")]
    public Task<StudentFeeAccount> OptionalHeads(Guid id, SetOptionalHeadsRequest req, CancellationToken ct) => accounts.SetOptionalHeadsAsync(id, req, ct);

    [HttpPost("students/{id:guid}/concessions")]
    public Task<StudentFeeAccount> AddConcession(Guid id, AddConcessionRequest req, CancellationToken ct) => accounts.AddConcessionAsync(id, req, ct);

    [HttpPost("concessions/{id:guid}/withdraw")]
    public Task<StudentFeeAccount> WithdrawConcession(Guid id, ReasonRequest req, CancellationToken ct) => accounts.RemoveConcessionAsync(id, req, ct);

    [HttpPost("students/{id:guid}/charges")]
    public Task<StudentFeeAccount> AddCharge(Guid id, AddChargeRequest req, CancellationToken ct) => accounts.AddChargeAsync(id, req, ct);

    [HttpPost("demands/{id:guid}/cancel")]
    public Task<StudentFeeAccount> CancelCharge(Guid id, ReasonRequest req, CancellationToken ct) => accounts.CancelChargeAsync(id, req, ct);

    [HttpPost("demands/{id:guid}/waive")]
    public Task<StudentFeeAccount> Waive(Guid id, WaiveRequest req, CancellationToken ct) => accounts.WaiveAsync(id, req, ct);

    [HttpPost("students/{id:guid}/late-fee-exemption")]
    public Task<StudentFeeAccount> Exempt(Guid id, [FromQuery] Guid? demandId, ReasonRequest req, CancellationToken ct) => accounts.ExemptLateFeeAsync(id, demandId, req, ct);

    [HttpDelete("students/{id:guid}/late-fee-exemption")]
    public Task<StudentFeeAccount> RemoveExemption(Guid id, [FromQuery] Guid? demandId, CancellationToken ct) => accounts.RemoveExemptionAsync(id, demandId, ct);

    [HttpPost("carry-forward"), HasPermission(P.FeesConfigure)]
    public Task<CarryForwardResult> CarryForward(CarryForwardRequest req, CancellationToken ct) => accounts.CarryForwardAsync(req, ct);

    [HttpPost("students/{id:guid}/payments"), HasPermission(P.FeesCollect)]
    public Task<ReceiptView> Collect(Guid id, CollectRequest req, CancellationToken ct) => collection.CollectAsync(id, req, ct);

    [HttpGet("students/{id:guid}/settlement")]
    public Task<SettlementPreview> Settlement(Guid id, [FromQuery] DateOnly leavingDate, CancellationToken ct) => settlement.PreviewAsync(id, leavingDate, ct);

    [HttpPost("students/{id:guid}/settlement")]
    public Task<SettlementPreview> Settle(Guid id, SettleRequest req, CancellationToken ct) => settlement.SettleAsync(id, req, ct);
}

/// <summary>Cashier counters, receipts and refunds.</summary>
[ApiController]
[Route("api/v1/fees")]
[Authorize(Policies.SchoolMember)]
public class FeeCounterController(CollectionService collection, RefundService refunds) : ControllerBase
{
    [HttpGet("shifts/current"), HasPermission(P.FeesCollect)]
    public async Task<ActionResult<ShiftView?>> Current(CancellationToken ct) => Ok(await collection.CurrentShiftAsync(ct));

    [HttpPost("shifts"), HasPermission(P.FeesCollect)]
    public Task<ShiftView> Open(OpenShiftRequest req, CancellationToken ct) => collection.OpenShiftAsync(req, ct);

    [HttpPost("shifts/{id:guid}/close"), HasPermission(P.FeesCollect)]
    public Task<ShiftView> Close(Guid id, CloseShiftRequest req, CancellationToken ct) => collection.CloseShiftAsync(id, req, ct);

    [HttpPost("shifts/{id:guid}/verify")]
    public Task<ShiftView> Verify(Guid id, CancellationToken ct) => collection.VerifyShiftAsync(id, ct);

    [HttpGet("shifts")]
    public Task<IReadOnlyList<ShiftView>> Shifts([FromQuery] DateOnly? from, [FromQuery] DateOnly? to, CancellationToken ct) => collection.ShiftsAsync(from, to, ct);

    [HttpGet("receipts")]
    public Task<PagedResult<ReceiptListItem>> Receipts([FromQuery] ReceiptQuery q, CancellationToken ct) => collection.ReceiptsAsync(q, ct);

    [HttpGet("receipts/{id:guid}")]
    public Task<ReceiptView> Receipt(Guid id, CancellationToken ct) => collection.ReceiptAsync(id, ct);

    [HttpGet("receipts/{id:guid}/pdf")]
    public async Task<IActionResult> ReceiptPdf(Guid id, [FromQuery] bool duplicate, CancellationToken ct)
    {
        var (content, name) = await collection.ReceiptPdfAsync(id, duplicate, ct);
        return File(content, "application/pdf", name);
    }

    [HttpPost("receipts/{id:guid}/cancel"), HasPermission(P.ReceiptsCancel)]
    public Task<ReceiptView> Cancel(Guid id, ReasonRequest req, CancellationToken ct) => collection.CancelReceiptAsync(id, req, ct);

    [HttpGet("refunds")]
    public Task<IReadOnlyList<RefundView>> Refunds([FromQuery] RefundStatus? status, CancellationToken ct) => refunds.ListAsync(status, ct);

    [HttpPost("refunds"), HasPermission(P.FeesRefundRequest)]
    public Task<RefundView> RequestRefund(RequestRefundRequest req, CancellationToken ct) => refunds.RequestAsync(req, ct);

    [HttpPost("refunds/{id:guid}/approve"), HasPermission(P.FeesRefundApprove)]
    public Task<RefundView> Approve(Guid id, CancellationToken ct) => refunds.ApproveAsync(id, ct);

    [HttpPost("refunds/{id:guid}/reject"), HasPermission(P.FeesRefundApprove)]
    public Task<RefundView> Reject(Guid id, ReasonRequest req, CancellationToken ct) => refunds.RejectAsync(id, req, ct);

    [HttpPost("refunds/{id:guid}/complete")]
    public Task<RefundView> Complete(Guid id, CompleteRefundRequest req, CancellationToken ct) => refunds.CompleteAsync(id, req, ct);

    /// <summary>Asks the gateway for the latest status of a refund that is still processing.</summary>
    [HttpPost("refunds/{id:guid}/check")]
    public Task<RefundView> Check(Guid id, CancellationToken ct) => refunds.CheckGatewayAsync(id, ct);
}

/// <summary>Fee reports (finance.reports or fees.configure), reminders and the fee dashboard.</summary>
[ApiController]
[Route("api/v1/fees")]
[Authorize(Policies.SchoolMember)]
public class FeeReportsController(FeeReportService reports) : ControllerBase
{
    [HttpGet("dashboard")]
    public Task<FeeDashboard> Dashboard(CancellationToken ct) => reports.DashboardAsync(ct);

    [HttpGet("reports/collection")]
    public Task<CollectionReportDto> Collection([FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] PaymentMode? mode, CancellationToken ct) =>
        reports.CollectionAsync(from, to, mode, ct);

    [HttpGet("reports/collection/export")]
    public async Task<IActionResult> CollectionExport([FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] PaymentMode? mode, CancellationToken ct)
    {
        var (c, n) = await reports.CollectionExcelAsync(from, to, mode, ct);
        return File(c, Xlsx.Mime, n);
    }

    [HttpGet("reports/defaulters")]
    public Task<IReadOnlyList<DefaulterRow>> Defaulters([FromQuery] DefaulterQuery q, CancellationToken ct) => reports.DefaultersAsync(q, ct);

    [HttpGet("reports/defaulters/export")]
    public async Task<IActionResult> DefaultersExport([FromQuery] DefaulterQuery q, CancellationToken ct)
    {
        var (c, n) = await reports.DefaultersExcelAsync(q, ct);
        return File(c, Xlsx.Mime, n);
    }

    [HttpPost("reports/defaulters/remind")]
    public Task<RemindResult> Remind(RemindRequest req, CancellationToken ct) => reports.RemindAsync(req, ct);

    [HttpGet("reports/summary")]
    public Task<FeeSummaryReport> Summary([FromQuery] Guid? sessionId, CancellationToken ct) => reports.SummaryAsync(sessionId, ct);

    [HttpGet("reports/summary/export")]
    public async Task<IActionResult> SummaryExport([FromQuery] Guid? sessionId, CancellationToken ct)
    {
        var (c, n) = await reports.SummaryExcelAsync(sessionId, ct);
        return File(c, Xlsx.Mime, n);
    }

    [HttpGet("reports/concessions")]
    public Task<IReadOnlyList<ConcessionRow>> Concessions([FromQuery] Guid? sessionId, CancellationToken ct) => reports.ConcessionsAsync(sessionId, ct);

    [HttpGet("reports/concessions/export")]
    public async Task<IActionResult> ConcessionsExport([FromQuery] Guid? sessionId, CancellationToken ct)
    {
        var (c, n) = await reports.ConcessionsExcelAsync(sessionId, ct);
        return File(c, Xlsx.Mime, n);
    }
}

/// <summary>Salaries and payroll (salary.manage), and each employee's own payslips.</summary>
[ApiController]
[Route("api/v1/payroll")]
[Authorize(Policies.SchoolMember)]
public class PayrollController(PayrollService payroll) : ControllerBase
{
    [HttpGet("employees"), HasPermission(P.SalaryManage)]
    public Task<IReadOnlyList<EmployeePayRow>> Employees(CancellationToken ct) => payroll.EmployeesWithPayAsync(ct);

    [HttpGet("structures/{type}/{employeeId:guid}"), HasPermission(P.SalaryManage)]
    public Task<IReadOnlyList<SalaryStructureView>> History(EmployeeType type, Guid employeeId, CancellationToken ct) => payroll.HistoryAsync(type, employeeId, ct);

    [HttpPost("structures"), HasPermission(P.SalaryManage)]
    public Task<SalaryStructureView> AddStructure(SaveSalaryStructureRequest req, CancellationToken ct) => payroll.SaveStructureAsync(null, req, ct);

    [HttpPut("structures/{id:guid}"), HasPermission(P.SalaryManage)]
    public Task<SalaryStructureView> UpdateStructure(Guid id, SaveSalaryStructureRequest req, CancellationToken ct) => payroll.SaveStructureAsync(id, req, ct);

    [HttpDelete("structures/{id:guid}"), HasPermission(P.SalaryManage)]
    public async Task<IActionResult> DeleteStructure(Guid id, CancellationToken ct) { await payroll.DeleteStructureAsync(id, ct); return NoContent(); }

    [HttpGet("months/{year:int}/{month:int}"), HasPermission(P.SalaryManage)]
    public Task<PayrollMonthView> Month(int year, int month, CancellationToken ct) => payroll.MonthAsync(year, month, ct);

    [HttpPost("months/{year:int}/{month:int}/adjustments"), HasPermission(P.SalaryManage)]
    public Task<PayrollMonthView> AddAdjustment(int year, int month, AddAdjustmentRequest req, CancellationToken ct) => payroll.AddAdjustmentAsync(year, month, req, ct);

    [HttpDelete("adjustments/{id:guid}"), HasPermission(P.SalaryManage)]
    public Task<PayrollMonthView> DeleteAdjustment(Guid id, CancellationToken ct) => payroll.DeleteAdjustmentAsync(id, ct);

    [HttpPost("months/{year:int}/{month:int}/finalize"), HasPermission(P.SalaryManage)]
    public Task<PayrollMonthView> Finalize(int year, int month, CancellationToken ct) => payroll.FinalizeAsync(year, month, ct);

    [HttpPost("months/{year:int}/{month:int}/pay"), HasPermission(P.SalaryManage)]
    public Task<PayrollMonthView> Pay(int year, int month, PaySalariesRequest req, CancellationToken ct) => payroll.PayAsync(year, month, req, ct);

    [HttpGet("months/{year:int}/{month:int}/export"), HasPermission(P.SalaryManage)]
    public async Task<IActionResult> Export(int year, int month, CancellationToken ct)
    {
        var (c, n) = await payroll.RegisterExcelAsync(year, month, ct);
        return File(c, Xlsx.Mime, n);
    }

    [HttpPost("salaries/{id:guid}/correct"), HasPermission(P.SalaryManage)]
    public Task<PayrollMonthView> Correct(Guid id, CorrectSalaryRequest req, CancellationToken ct) => payroll.CorrectAsync(id, req, ct);

    [HttpGet("salaries/{id:guid}/payslip")]
    public Task<PayslipView> Payslip(Guid id, CancellationToken ct) => payroll.PayslipAsync(id, ct);

    [HttpGet("salaries/{id:guid}/payslip/pdf")]
    public async Task<IActionResult> PayslipPdf(Guid id, CancellationToken ct)
    {
        var (c, n) = await payroll.PayslipPdfAsync(id, ct);
        return File(c, "application/pdf", n);
    }

    [HttpGet("my-payslips")]
    public Task<IReadOnlyList<MyPayslip>> Mine(CancellationToken ct) => payroll.MineAsync(ct);
}
