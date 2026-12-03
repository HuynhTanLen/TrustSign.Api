using Microsoft.EntityFrameworkCore;
using TrustSign.Common.Enums;
using TrustSign.Domain.Entities.Identity;
using TrustSign.Domain.IRepositories.Identity;

namespace TrustSign.Domain.Repositories.Identity;

internal sealed class EfTenantRepository(TrustSignDbContext db) : ITenantRepository
{
    public Task<Tenant?> FindByIdAsync(Guid tenantId, CancellationToken cancel) =>
        db.Tenants.FirstOrDefaultAsync(tenant => tenant.Id == tenantId, cancel);

    public Task<bool> TaxCodeInUseAsync(string taxCode, Guid exceptTenantId, CancellationToken cancel) =>
        db.Tenants.AnyAsync(
            tenant => tenant.Id != exceptTenantId &&
                tenant.TaxCode == taxCode &&
                (tenant.VerificationStatus == TenantVerificationStatus.Pending ||
                    tenant.VerificationStatus == TenantVerificationStatus.Verified),
            cancel);

    public async Task<IReadOnlyList<UserTenantMembership>> GetUserTenantsAsync(Guid userId, CancellationToken cancel)
    {
        var rows = await (
            from membership in db.Memberships
            join tenant in db.Tenants on membership.TenantId equals tenant.Id
            where membership.UserId == userId
            orderby membership.JoinedAt
            select new { Tenant = tenant, Membership = membership })
            .ToListAsync(cancel);

        return rows.Select(row => new UserTenantMembership(row.Tenant, row.Membership)).ToList();
    }

    public Task<Membership?> FindMembershipAsync(Guid tenantId, Guid userId, CancellationToken cancel) =>
        db.Memberships.FirstOrDefaultAsync(
            membership => membership.TenantId == tenantId && membership.UserId == userId,
            cancel);

    public async Task<IReadOnlyList<Membership>> GetMembersAsync(Guid tenantId, CancellationToken cancel) =>
        await db.Memberships
            .Where(membership => membership.TenantId == tenantId)
            .OrderBy(membership => membership.JoinedAt)
            .ToListAsync(cancel);

    public async Task AddTenantWithOwnerAsync(Tenant tenant, Membership ownerMembership, CancellationToken cancel)
    {
        db.Tenants.Add(tenant);
        db.Memberships.Add(ownerMembership);
        await db.SaveChangesAsync(cancel);
    }

    public Task SaveChangesAsync(CancellationToken cancel) =>
        db.SaveChangesAsync(cancel);
}
