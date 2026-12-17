using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SchoolERP.API.Security;
using SchoolERP.Application.Mobile;

namespace SchoolERP.API.Controllers;

/// <summary>Endpoints for the mobile apps, resolved from the signed-in user.</summary>
[ApiController]
[Route("api/v1/me")]
[Authorize(Policies.SchoolMember)]
public class MeController(MeService me) : ControllerBase
{
    /// <summary>A parent's linked children (for the child switcher).</summary>
    [HttpGet("children")]
    public Task<IReadOnlyList<ChildSummary>> Children(CancellationToken ct) => me.ChildrenAsync(ct);

    /// <summary>Student home screen. Students get their own; parents pass studentId (default: first child).</summary>
    [HttpGet("student-dashboard")]
    public Task<StudentDashboard> StudentDashboard([FromQuery] Guid? studentId, CancellationToken ct) => me.StudentDashboardAsync(studentId, ct);

    [HttpGet("teacher-dashboard")]
    public Task<TeacherDashboard> TeacherDashboard(CancellationToken ct) => me.TeacherDashboardAsync(ct);

    /// <summary>Register this phone for push notifications (FCM token on Android, APNs on iOS).</summary>
    [HttpPost("devices")]
    public async Task<IActionResult> RegisterDevice(RegisterDeviceRequest req, CancellationToken ct) { await me.RegisterDeviceAsync(req, ct); return NoContent(); }

    [HttpDelete("devices")]
    public async Task<IActionResult> UnregisterDevice([FromQuery] string token, CancellationToken ct) { await me.UnregisterDeviceAsync(token, ct); return NoContent(); }

    [HttpPut("preferences")]
    public async Task<IActionResult> Preferences(PreferencesRequest req, CancellationToken ct) { await me.SetPreferencesAsync(req, ct); return NoContent(); }
}
