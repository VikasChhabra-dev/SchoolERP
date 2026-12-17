using System.Security.Cryptography;
using System.Text;
using SchoolERP.Application.Common;
using SchoolERP.Domain.Authorization;

namespace SchoolERP.Application.Transport;

/// <summary>transport.manage runs the fleet; transport.read sees routes; students and parents see their own transport.</summary>
public sealed class TransportAccess(ICurrentUser caller, StudentAccessService students)
{
    public Guid UserId => caller.UserId ?? throw new UnauthorizedAppException("Not signed in.");
    public bool CanManage => caller.HasPermission(PermissionCatalog.Codes.TransportManage);
    public bool CanRead => CanManage || caller.HasPermission(PermissionCatalog.Codes.TransportRead) || caller.HasPermission(PermissionCatalog.Codes.StudentsRead);
    public void EnsureManage() { if (!CanManage) throw new ForbiddenException(); }
    public void EnsureRead() { if (!CanRead) throw new ForbiddenException(); }
    public async Task<bool> CanSeeStudentAsync(Guid studentId, CancellationToken ct) => CanManage || (await students.GetScopeAsync(ct)).Allows(studentId);
    public async Task<bool> OfficeWideAsync(CancellationToken ct) => CanManage || (await students.GetScopeAsync(ct)).AllInSchool;
}

public static class TransportDocs
{
    /// <summary>GPS device keys: shown once, stored as SHA-256 (hex).</summary>
    public static string NewKey() => Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
    public static string Hash(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))).ToLowerInvariant();
    public static bool KeyMatches(string key, string? hash) =>
        hash is not null && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Hash(key)), Encoding.ASCII.GetBytes(hash));
}

public sealed class DocumentAlertBuilder(DateOnly today, int warnDays)
{
    public DocumentAlert For(string document, DateOnly? validTill)
    {
        var left = TransportMath.DaysLeft(validTill, today);
        var level = left is null ? "missing" : left < 0 ? "expired" : left <= warnDays ? "soon" : "ok";
        return new DocumentAlert(document, validTill, left, level);
    }
}
