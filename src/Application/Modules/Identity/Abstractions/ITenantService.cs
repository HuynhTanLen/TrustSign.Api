using TrustSign.Common;

namespace TrustSign.Application.Modules.Identity;

public interface ITenantService
{
    Task<Result<TenantSessionResponseDto>> CreateTenantAsync(
        Guid userId,
        Guid sessionId,
        CreateTenantRequestDto request,
        CancellationToken cancel);

    Task<Result<IReadOnlyList<TenantDto>>> GetMyTenantsAsync(Guid userId, CancellationToken cancel);

    Task<Result<TenantDto>> GetCurrentTenantAsync(Guid tenantId, Guid userId, CancellationToken cancel);

    Task<Result<TenantDto>> UpdateCurrentTenantAsync(
        Guid tenantId,
        Guid actorUserId,
        UpdateTenantRequestDto request,
        CancellationToken cancel);

    Task<Result<TenantDto>> SetApprovalRuleAsync(
        Guid tenantId,
        Guid actorUserId,
        ApprovalRuleRequestDto request,
        CancellationToken cancel);

    Task<Result<AuthResponseDto>> SwitchTenantAsync(
        Guid userId,
        Guid sessionId,
        Guid targetTenantId,
        CancellationToken cancel);
}
