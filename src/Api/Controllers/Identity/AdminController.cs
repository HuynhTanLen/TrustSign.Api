using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TrustSign.Api.Http;
using TrustSign.Api.Security;
using TrustSign.Application.Modules.Identity;
using TrustSign.Application.Modules.Media;
using TrustSign.Application.Modules.Pki;
using TrustSign.Common;
using TrustSign.Common.Errors;

namespace TrustSign.Api.Controllers.Identity;

/// <summary>Quản trị nền tảng (F14, ADM-01): chỉ tài khoản có vai trò Admin.</summary>
[ApiController]
[Route("api/admin")]
[Authorize(Roles = "Admin")]
public sealed class AdminController(IAdminService admin, ITenantVerificationService verification, IPkiService pki) : ControllerBase
{
    /// <summary>Số liệu tổng quan nền tảng (RPT-02).</summary>
    [HttpGet("stats")]
    public async Task<IActionResult> Stats(CancellationToken cancel) => Ok(await admin.GetStatsAsync(cancel));

    [HttpPost("tenants/{id:guid}/verification/approve")]
    public Task<IActionResult> ApproveVerification(Guid id, CancellationToken cancel) =>
        AsAdminAsync(adminId => verification.ApproveAsync(adminId, id, cancel));

    [HttpPost("tenants/{id:guid}/verification/reject")]
    public Task<IActionResult> RejectVerification(Guid id, [FromBody] AdminRejectVerificationRequestDto request, CancellationToken cancel) =>
        AsAdminAsync(adminId => verification.RejectAsync(adminId, id, request.Reason, cancel));

    /// <summary>Giấy đăng ký kinh doanh; cần Bearer của quản trị viên nên giao diện tải bằng fetch rồi mở dạng blob.</summary>
    [HttpGet("tenants/{id:guid}/business-license")]
    public async Task<IActionResult> BusinessLicense(Guid id, CancellationToken cancel)
    {
        Result<byte[]> result = await verification.GetLicenseAsync(id, cancel);
        if (result.IsFailure)
        {
            return this.ToProblem(result.Error);
        }

        Response.Headers.CacheControl = "no-store";
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(result.Value, MediaContent.ContentTypeOf(result.Value));
    }

    [HttpGet("tenants")]
    public async Task<IActionResult> ListTenants(CancellationToken cancel) =>
        Ok(await admin.ListTenantsAsync(cancel));

    [HttpGet("tenants/{id:guid}")]
    public async Task<IActionResult> GetTenant(Guid id, CancellationToken cancel) =>
        ToActionResult(await admin.GetTenantAsync(id, cancel));

    [HttpPost("tenants/{id:guid}/lock")]
    public Task<IActionResult> LockTenant(Guid id, [FromBody] AdminLockRequestDto request, CancellationToken cancel) =>
        AsAdminAsync(adminId => admin.LockTenantAsync(adminId, id, request.Reason, cancel));

    [HttpPost("tenants/{id:guid}/unlock")]
    public Task<IActionResult> UnlockTenant(Guid id, CancellationToken cancel) =>
        AsAdminAsync(adminId => admin.UnlockTenantAsync(adminId, id, cancel));

    [HttpGet("users")]
    public async Task<IActionResult> ListUsers(CancellationToken cancel) =>
        Ok(await admin.ListUsersAsync(cancel));

    [HttpGet("users/{id:guid}")]
    public async Task<IActionResult> GetUser(Guid id, CancellationToken cancel) =>
        ToActionResult(await admin.GetUserAsync(id, cancel));

    [HttpPost("users/{id:guid}/lock")]
    public Task<IActionResult> LockUser(Guid id, [FromBody] AdminLockRequestDto request, CancellationToken cancel) =>
        AsAdminAsync(adminId => admin.LockUserAsync(adminId, id, request.Reason, cancel));

    [HttpPost("users/{id:guid}/unlock")]
    public Task<IActionResult> UnlockUser(Guid id, CancellationToken cancel) =>
        AsAdminAsync(adminId => admin.UnlockUserAsync(adminId, id, cancel));

    /// <summary>CA nội bộ và chứng thư đã cấp (F14); tên doanh nghiệp là bên gửi hợp đồng, kể cả khi người ký là đối tác ngoài.</summary>
    [HttpGet("certificates")]
    public async Task<IActionResult> ListCertificates(CancellationToken cancel)
    {
        CertificateListDto list = await pki.ListCertificatesAsync(cancel);
        Dictionary<Guid, string> names = (await admin.ListTenantsAsync(cancel)).ToDictionary(t => t.Id, t => t.Name);
        return Ok(new
        {
            list.Authority,
            Items = list.Items.Select(c => new
            {
                c.Serial,
                c.Subject,
                c.SubjectEmail,
                TenantName = names.GetValueOrDefault(c.TenantId, "Không rõ"),
                c.ValidFrom,
                c.ValidTo,
                c.Revoked,
                c.RevokeReason,
            }),
        });
    }

    /// <summary>Thu hồi chứng thư của một lượt ký (F14); trang xác minh và chi tiết hợp đồng sẽ báo chữ ký không còn hợp lệ.</summary>
    [HttpPost("certificates/{serial}/revoke")]
    public Task<IActionResult> RevokeCertificate(string serial, [FromBody] AdminRejectVerificationRequestDto request, CancellationToken cancel) =>
        AsAdminAsync(adminId => pki.RevokeAsync(adminId, serial, request.Reason ?? string.Empty, cancel));

    private IActionResult ToActionResult<T>(Result<T> result) =>
        result.IsSuccess ? Ok(result.Value) : this.ToProblem(result.Error);

    private async Task<IActionResult> AsAdminAsync(Func<Guid, Task<Result>> action)
    {
        if (User.GetUserId() is not { } adminId)
        {
            return this.ToProblem(IdentityErrors.SessionInvalid);
        }

        Result result = await action(adminId);
        return result.IsSuccess ? NoContent() : this.ToProblem(result.Error);
    }
}
