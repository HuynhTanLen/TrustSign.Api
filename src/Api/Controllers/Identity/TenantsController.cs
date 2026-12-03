using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TrustSign.Api.Http;
using TrustSign.Api.Security;
using TrustSign.Application.Modules.Identity;
using TrustSign.Common;
using TrustSign.Common.Errors;

namespace TrustSign.Api.Controllers.Identity;

[ApiController]
[Route("api/tenants")]
public sealed class TenantsController(ITenantService tenants, ITenantVerificationService verification) : ControllerBase
{
    /// <summary>Chủ doanh nghiệp nộp giấy đăng ký kinh doanh (PDF/JPEG/PNG, tối đa 5 MB) để xác thực pháp nhân.</summary>
    [Authorize(Policy = AuthorizationPolicies.TenantOwnerOnly)]
    [HttpPost("current/verification")]
    [RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<IActionResult> SubmitVerification([FromForm] IFormFile? license, CancellationToken cancel)
    {
        if (User.GetTenantId() is not { } tenantId || User.GetUserId() is not { } userId)
        {
            return this.ToProblem(IdentityErrors.TenantAccessDenied);
        }

        if (license is null || license.Length is <= 0 or > TenantVerificationErrors.MaxLicenseBytes)
        {
            return this.ToProblem(TenantVerificationErrors.LicenseInvalid);
        }

        await using Stream stream = license.OpenReadStream();
        using MemoryStream buffer = new((int)license.Length);
        await stream.CopyToAsync(buffer, cancel);

        Result<TenantDto> result = await verification.SubmitAsync(tenantId, userId, buffer.ToArray(), cancel);
        return result.IsSuccess ? Ok(result.Value) : this.ToProblem(result.Error);
    }

    [Authorize]
    [HttpPost]
    public async Task<IActionResult> CreateTenant([FromBody] CreateTenantRequestDto request, CancellationToken cancel)
    {
        if (User.GetUserId() is not { } userId || User.GetSessionId() is not { } sessionId)
        {
            return this.ToProblem(IdentityErrors.SessionInvalid);
        }

        Result<TenantSessionResponseDto> result = await tenants.CreateTenantAsync(userId, sessionId, request, cancel);
        return result.IsSuccess ? StatusCode(StatusCodes.Status201Created, result.Value) : this.ToProblem(result.Error);
    }

    [Authorize]
    [HttpGet("mine")]
    public async Task<IActionResult> GetMine(CancellationToken cancel)
    {
        if (User.GetUserId() is not { } userId)
        {
            return this.ToProblem(IdentityErrors.SessionInvalid);
        }

        Result<IReadOnlyList<TenantDto>> result = await tenants.GetMyTenantsAsync(userId, cancel);
        return result.IsSuccess ? Ok(result.Value) : this.ToProblem(result.Error);
    }

    [Authorize(Policy = AuthorizationPolicies.TenantMember)]
    [HttpGet("current")]
    public async Task<IActionResult> GetCurrent(CancellationToken cancel)
    {
        if (User.GetTenantId() is not { } tenantId || User.GetUserId() is not { } userId)
        {
            return this.ToProblem(IdentityErrors.TenantAccessDenied);
        }

        Result<TenantDto> result = await tenants.GetCurrentTenantAsync(tenantId, userId, cancel);
        return result.IsSuccess ? Ok(result.Value) : this.ToProblem(result.Error);
    }

    [Authorize(Policy = AuthorizationPolicies.TenantOwnerOnly)]
    [HttpPut("current/approval-rule")]
    public async Task<IActionResult> SetApprovalRule(
        [FromBody] ApprovalRuleRequestDto request,
        CancellationToken cancel)
    {
        if (User.GetTenantId() is not { } tenantId || User.GetUserId() is not { } userId)
        {
            return this.ToProblem(IdentityErrors.TenantAccessDenied);
        }

        Result<TenantDto> result = await tenants.SetApprovalRuleAsync(tenantId, userId, request, cancel);
        return result.IsSuccess ? Ok(result.Value) : this.ToProblem(result.Error);
    }

    [Authorize(Policy = AuthorizationPolicies.TenantOwnerOnly)]
    [HttpPatch("current")]
    public async Task<IActionResult> UpdateCurrent(
        [FromBody] UpdateTenantRequestDto request,
        CancellationToken cancel)
    {
        if (User.GetTenantId() is not { } tenantId || User.GetUserId() is not { } userId)
        {
            return this.ToProblem(IdentityErrors.TenantAccessDenied);
        }

        Result<TenantDto> result = await tenants.UpdateCurrentTenantAsync(tenantId, userId, request, cancel);
        return result.IsSuccess ? Ok(result.Value) : this.ToProblem(result.Error);
    }

    [Authorize]
    [HttpPost("{tenantId:guid}/switch")]
    public async Task<IActionResult> SwitchTenant(Guid tenantId, CancellationToken cancel)
    {
        if (User.GetUserId() is not { } userId || User.GetSessionId() is not { } sessionId)
        {
            return this.ToProblem(IdentityErrors.SessionInvalid);
        }

        Result<AuthResponseDto> result = await tenants.SwitchTenantAsync(userId, sessionId, tenantId, cancel);
        return result.IsSuccess ? Ok(result.Value) : this.ToProblem(result.Error);
    }

}
