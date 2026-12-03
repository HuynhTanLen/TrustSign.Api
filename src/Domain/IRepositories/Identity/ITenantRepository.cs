using TrustSign.Domain.Entities.Identity;

namespace TrustSign.Domain.IRepositories.Identity;

public sealed record UserTenantMembership(Tenant Tenant, Membership Membership);

public interface ITenantRepository
{
    Task<Tenant?> FindByIdAsync(Guid tenantId, CancellationToken cancel);

    /// <summary>Có doanh nghiệp khác (không tính <paramref name="exceptTenantId"/>) đang chờ duyệt hoặc đã xác thực với mã số thuế này không.</summary>
    Task<bool> TaxCodeInUseAsync(string taxCode, Guid exceptTenantId, CancellationToken cancel);

    Task<IReadOnlyList<UserTenantMembership>> GetUserTenantsAsync(Guid userId, CancellationToken cancel);

    Task<Membership?> FindMembershipAsync(Guid tenantId, Guid userId, CancellationToken cancel);

    Task<IReadOnlyList<Membership>> GetMembersAsync(Guid tenantId, CancellationToken cancel);

    Task AddTenantWithOwnerAsync(Tenant tenant, Membership ownerMembership, CancellationToken cancel);

    Task SaveChangesAsync(CancellationToken cancel);
}
