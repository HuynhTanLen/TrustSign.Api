using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TrustSign.Api.Http;
using TrustSign.Api.Security;
using TrustSign.Application.Modules.Contracts;
using TrustSign.Application.Modules.Identity;
using TrustSign.Common;
using TrustSign.Common.Enums;
using TrustSign.Common.Errors;
using TrustSign.Domain.Entities.Contracts;

namespace TrustSign.Api.Controllers.Contracts;

[ApiController]
[Route("api/contracts")]
public sealed class ContractsController(IContractService contractService) : ControllerBase
{
    // Multipart không tự bind được danh sách object, nên người nhận đi kèm dưới dạng một trường JSON.
    private static readonly JsonSerializerOptions SignersJsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    [Authorize(Policy = AuthorizationPolicies.TenantMember)]
    [HttpGet]
    public async Task<IActionResult> List(
        [FromQuery] string? query,
        [FromQuery] string? status,
        CancellationToken cancel)
    {
        if (User.GetTenantId() is not { } tenantId ||
            User.GetUserId() is not { } userId ||
            User.GetTenantRole() is not { } role)
        {
            return this.ToProblem(IdentityErrors.TenantAccessDenied);
        }

        Result<IReadOnlyList<ContractListItemDto>> result =
            await contractService.ListAsync(tenantId, userId, role, query, status, cancel);

        return result.IsSuccess ? Ok(result.Value) : this.ToProblem(result.Error);
    }

    [Authorize(Policy = AuthorizationPolicies.TenantMember)]
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id, CancellationToken cancel)
    {
        if (User.GetTenantId() is not { } tenantId ||
            User.GetUserId() is not { } userId ||
            User.GetTenantRole() is not { } role)
        {
            return this.ToProblem(IdentityErrors.TenantAccessDenied);
        }

        Result<ContractDetailDto> result =
            await contractService.GetByIdAsync(tenantId, userId, role, id, cancel);

        return result.IsSuccess ? Ok(result.Value) : this.ToProblem(result.Error);
    }

    [Authorize(Policy = AuthorizationPolicies.TenantMember)]
    [HttpPost("from-template")]
    public async Task<IActionResult> CreateFromTemplate(
        [FromBody] CreateFromTemplateRequestDto request,
        CancellationToken cancel)
    {
        if (User.GetTenantId() is not { } tenantId ||
            User.GetUserId() is not { } userId)
        {
            return this.ToProblem(IdentityErrors.TenantAccessDenied);
        }

        Result<CreatedContractResponseDto> result =
            await contractService.CreateFromTemplateAsync(tenantId, userId, request, cancel);

        return result.IsSuccess
            ? StatusCode(StatusCodes.Status201Created, result.Value)
            : this.ToProblem(result.Error);
    }

    [Authorize(Policy = AuthorizationPolicies.TenantMember)]
    [HttpPost("upload")]
    [RequestSizeLimit(11 * 1024 * 1024)]
    public async Task<IActionResult> Upload(
        [FromForm] IFormFile? file,
        [FromForm] string? title,
        [FromForm] string? signers,
        CancellationToken cancel)
    {
        if (User.GetTenantId() is not { } tenantId ||
            User.GetUserId() is not { } userId)
        {
            return this.ToProblem(IdentityErrors.TenantAccessDenied);
        }

        if (file is null || file.Length is <= 0 or > Contract.MaxPdfSizeBytes)
        {
            return this.ToProblem(ContractErrors.InvalidPdfFile);
        }

        List<SetSignerItemDto>? signerItems = null;
        if (!string.IsNullOrWhiteSpace(signers))
        {
            try
            {
                signerItems = JsonSerializer.Deserialize<List<SetSignerItemDto>>(signers, SignersJsonOptions);
            }
            catch (JsonException)
            {
                return this.ToProblem(ContractErrors.InvalidSigners);
            }
        }

        await using MemoryStream ms = new((int)file.Length);
        await file.CopyToAsync(ms, cancel);

        Result<CreatedContractResponseDto> result = await contractService.UploadDraftAsync(
            tenantId, userId, title ?? string.Empty, ms.ToArray(), signerItems, cancel);

        return result.IsSuccess
            ? StatusCode(StatusCodes.Status201Created, result.Value)
            : this.ToProblem(result.Error);
    }

    /// <summary>Kiểm file ngay khi chọn để báo trước; <see cref="Upload"/> vẫn tự kiểm lại.</summary>
    [Authorize(Policy = AuthorizationPolicies.TenantMember)]
    [HttpPost("upload/check")]
    [RequestSizeLimit(11 * 1024 * 1024)]
    public async Task<IActionResult> CheckUpload([FromForm] IFormFile? file, CancellationToken cancel)
    {
        if (file is null || file.Length is <= 0 or > Contract.MaxPdfSizeBytes)
        {
            return this.ToProblem(ContractErrors.InvalidPdfFile);
        }

        await using MemoryStream ms = new((int)file.Length);
        await file.CopyToAsync(ms, cancel);

        Result result = await contractService.CheckUploadAsync(ms.ToArray(), cancel);
        return result.IsSuccess ? NoContent() : this.ToProblem(result.Error);
    }

    [Authorize(Policy = AuthorizationPolicies.TenantMember)]
    [HttpPut("{id:guid}/signers")]
    public async Task<IActionResult> SetSigners(
        Guid id,
        [FromBody] SetSignersRequestDto request,
        CancellationToken cancel)
    {
        if (User.GetTenantId() is not { } tenantId ||
            User.GetUserId() is not { } userId ||
            User.GetTenantRole() is not { } role)
        {
            return this.ToProblem(IdentityErrors.TenantAccessDenied);
        }

        Result result = await contractService.SetSignersAsync(tenantId, userId, role, id, request, cancel);
        return result.IsSuccess ? NoContent() : this.ToProblem(result.Error);
    }

    [Authorize(Policy = AuthorizationPolicies.TenantMember)]
    [HttpPost("{id:guid}/send")]
    public async Task<IActionResult> Send(
        Guid id,
        [FromBody] SendContractRequestDto request,
        CancellationToken cancel)
    {
        if (User.GetTenantId() is not { } tenantId ||
            User.GetUserId() is not { } userId ||
            User.GetTenantRole() is not { } role)
        {
            return this.ToProblem(IdentityErrors.TenantAccessDenied);
        }

        Result result = await contractService.SendForSigningAsync(tenantId, userId, role, id, request, cancel);
        return result.IsSuccess ? NoContent() : this.ToProblem(result.Error);
    }

    [Authorize(Policy = AuthorizationPolicies.TenantMember)]
    [HttpPost("{id:guid}/submit")]
    public async Task<IActionResult> Submit(Guid id, CancellationToken cancel)
    {
        if (User.GetTenantId() is not { } tenantId ||
            User.GetUserId() is not { } userId ||
            User.GetTenantRole() is not { } role)
        {
            return this.ToProblem(IdentityErrors.TenantAccessDenied);
        }

        Result result = await contractService.SubmitForApprovalAsync(tenantId, userId, role, id, cancel);
        return result.IsSuccess ? NoContent() : this.ToProblem(result.Error);
    }

    [Authorize(Policy = AuthorizationPolicies.ContractManagerOrOwner)]
    [HttpPost("{id:guid}/return")]
    public async Task<IActionResult> Return(
        Guid id,
        [FromBody] ReturnContractRequestDto request,
        CancellationToken cancel)
    {
        if (User.GetTenantId() is not { } tenantId ||
            User.GetUserId() is not { } userId ||
            User.GetTenantRole() is not { } role)
        {
            return this.ToProblem(IdentityErrors.TenantAccessDenied);
        }

        Result result = await contractService.ReturnForRevisionAsync(tenantId, userId, role, id, request.Reason, cancel);
        return result.IsSuccess ? NoContent() : this.ToProblem(result.Error);
    }

    [Authorize(Policy = AuthorizationPolicies.TenantMember)]
    [HttpPost("{id:guid}/remind")]
    public async Task<IActionResult> Remind(Guid id, CancellationToken cancel)
    {
        if (User.GetTenantId() is not { } tenantId ||
            User.GetUserId() is not { } userId ||
            User.GetTenantRole() is not { } role)
        {
            return this.ToProblem(IdentityErrors.TenantAccessDenied);
        }

        Result result = await contractService.RemindCurrentSignerAsync(tenantId, userId, role, id, cancel);
        return result.IsSuccess ? NoContent() : this.ToProblem(result.Error);
    }

    [Authorize(Policy = AuthorizationPolicies.TenantMember)]
    [HttpPost("{id:guid}/cancel")]
    public async Task<IActionResult> Cancel(Guid id, CancellationToken cancel)
    {
        if (User.GetTenantId() is not { } tenantId ||
            User.GetUserId() is not { } userId ||
            User.GetTenantRole() is not { } role)
        {
            return this.ToProblem(IdentityErrors.TenantAccessDenied);
        }

        Result result = await contractService.CancelAsync(tenantId, userId, role, id, cancel);
        return result.IsSuccess ? NoContent() : this.ToProblem(result.Error);
    }

}
