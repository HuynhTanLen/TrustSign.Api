using TrustSign.Common;
using TrustSign.Common.Enums;
using TrustSign.Common.Security;

namespace TrustSign.Api.Security;

public static class AuthorizationPolicies
{
    // Mỗi doanh nghiệp chỉ có một tài khoản: token mang vai trò cũ (thành viên đã bị gỡ) không còn được vào.
    public const string TenantMember = "TenantMember";
    public const string TenantOwnerOnly = "TenantOwnerOnly";

    public static IServiceCollection AddTrustSignAuthorization(this IServiceCollection services)
    {
        services.AddAuthorizationBuilder()
            .AddPolicy(TenantMember, policy => policy
                .RequireAuthenticatedUser()
                .RequireClaim(JwtClaims.TenantId)
                .RequireClaim(JwtClaims.TenantStatus, nameof(TenantStatus.Active))
                .RequireClaim(JwtClaims.TenantRole, nameof(TenantRole.TenantOwner)))
            .AddPolicy(TenantOwnerOnly, policy => policy
                .RequireAuthenticatedUser()
                .RequireClaim(JwtClaims.TenantId)
                .RequireClaim(JwtClaims.TenantStatus, nameof(TenantStatus.Active))
                .RequireClaim(JwtClaims.TenantRole, nameof(TenantRole.TenantOwner)));

        return services;
    }
}
