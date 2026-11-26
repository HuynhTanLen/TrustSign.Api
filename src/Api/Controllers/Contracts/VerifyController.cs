using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TrustSign.Api.Http;
using TrustSign.Api.Security;
using TrustSign.Application.Modules.Contracts;
using TrustSign.Common;
using TrustSign.Common.Errors;
using TrustSign.Domain.Entities.Contracts;

namespace TrustSign.Api.Controllers.Contracts;

/// <summary>Xác minh hợp đồng (F12).</summary>
[ApiController]
[Route("api/verify")]
public sealed class VerifyController(IContractInsightService insight) : ControllerBase
{
    /// <summary>Công khai: ai cầm file PDF cũng kiểm được chữ ký và nhật ký của hợp đồng.</summary>
    [AllowAnonymous]
    [HttpPost("file")]
    [RequestSizeLimit(11 * 1024 * 1024)]
    public async Task<IActionResult> VerifyFile([FromForm] IFormFile? file, CancellationToken cancel)
    {
        if (file is null || file.Length is <= 0 or > Contract.MaxPdfSizeBytes)
        {
            return this.ToProblem(ContractErrors.InvalidPdfFile);
        }

        await using MemoryStream ms = new((int)file.Length);
        await file.CopyToAsync(ms, cancel);
        return Ok(await insight.VerifyFileAsync(ms.ToArray(), cancel));
    }

    /// <summary>
    /// Chỉ thành viên doanh nghiệp sở hữu: mã chỉ có 9.000 giá trị mỗi năm nên để công khai thì dò được mọi hợp đồng.
    /// </summary>
    [Authorize(Policy = AuthorizationPolicies.TenantMember)]
    [HttpGet("{code}")]
    public async Task<IActionResult> VerifyByCode(string code, CancellationToken cancel)
    {
        if (User.GetTenantId() is not { } tenantId)
        {
            return this.ToProblem(IdentityErrors.TenantAccessDenied);
        }

        Result<VerifyResultDto> result = await insight.VerifyByCodeAsync(tenantId, code, cancel);
        return result.IsSuccess ? Ok(result.Value) : this.ToProblem(result.Error);
    }
}
