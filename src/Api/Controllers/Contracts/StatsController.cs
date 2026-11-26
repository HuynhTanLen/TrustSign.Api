using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TrustSign.Api.Http;
using TrustSign.Api.Security;
using TrustSign.Application.Modules.Contracts;
using TrustSign.Common.Errors;

namespace TrustSign.Api.Controllers.Contracts;

/// <summary>Bảng điều khiển doanh nghiệp (F13, F25, RPT-01).</summary>
[ApiController]
[Route("api/stats")]
[Authorize(Policy = AuthorizationPolicies.TenantMember)]
public sealed class StatsController(IContractInsightService insight) : ControllerBase
{
    [HttpGet("tenant")]
    public async Task<IActionResult> Tenant(CancellationToken cancel)
    {
        if (User.GetTenantId() is not { } tenantId ||
            User.GetUserId() is not { } userId ||
            User.GetTenantRole() is not { } role)
        {
            return this.ToProblem(IdentityErrors.TenantAccessDenied);
        }

        return Ok(await insight.GetTenantStatsAsync(tenantId, userId, role, cancel));
    }
}
