using TrustSign.Application.Modules.Audit;
using TrustSign.Application.Modules.Media;
using TrustSign.Application.Modules.Notifications;
using TrustSign.Application.Modules.Subscriptions;
using TrustSign.Common;
using TrustSign.Common.Enums;
using TrustSign.Common.Errors;
using TrustSign.Common.Validation;
using TrustSign.Domain.Entities.Identity;
using TrustSign.Domain.IRepositories.Identity;

namespace TrustSign.Application.Modules.Identity;

internal sealed class TenantService(
    IUserRepository users,
    ITenantRepository tenants,
    IRefreshTokenRepository refreshTokens,
    IAccessTokenIssuer tokenIssuer,
    ISubscriptionProvisioner subscriptionProvisioner,
    IAuditLogger auditLogger,
    IIdentityVerifiedChecker identityChecker,
    IMediaSigner mediaSigner,
    TimeProvider timeProvider) : ITenantService
{
    public async Task<Result<TenantSessionResponseDto>> CreateTenantAsync(
        Guid userId,
        Guid sessionId,
        CreateTenantRequestDto request,
        CancellationToken cancel)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 200)
        {
            return IdentityErrors.InvalidTenantName;
        }

        if (!string.IsNullOrWhiteSpace(request.TaxCode) && !TaxCodeValidator.IsValid(request.TaxCode))
        {
            return IdentityErrors.InvalidTaxCode;
        }

        if (!string.IsNullOrWhiteSpace(request.ContactEmail) && !EmailValidator.IsValid(request.ContactEmail))
        {
            return IdentityErrors.InvalidEmail;
        }

        if (!string.IsNullOrWhiteSpace(request.Phone) && !PhoneValidator.IsValid(request.Phone))
        {
            return IdentityErrors.InvalidPhoneNumber;
        }

        if (!string.IsNullOrWhiteSpace(request.RepresentativeName) && request.RepresentativeName.Trim().Length > 100)
        {
            return IdentityErrors.InvalidRepresentativeName;
        }

        if (!string.IsNullOrWhiteSpace(request.RepresentativeTitle) && request.RepresentativeTitle.Trim().Length > 100)
        {
            return IdentityErrors.InvalidRepresentativeTitle;
        }

        if (!string.IsNullOrWhiteSpace(request.RepresentativeEmail) && !EmailValidator.IsValid(request.RepresentativeEmail))
        {
            return IdentityErrors.InvalidRepresentativeEmail;
        }

        Tenant.Signatory? signatory = SignatoryOf(
            request.SignatorySameAsRepresentative, request.SignatoryName, request.SignatoryTitle, request.SignatoryEmail, request.SignatoryAuthorization);
        if (Tenant.ValidateSignatory(signatory) is { } signatoryError)
        {
            return signatoryError;
        }

        Tenant.BusinessRegistration registration = new(request.FirstRegisteredOn, request.LicenseIssuedOn, request.LicenseIssuedBy, request.LicenseNumber);
        if (Tenant.ValidateRegistration(registration, DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime)) is { } registrationError)
        {
            return registrationError;
        }

        User? user = await users.FindByIdAsync(userId, cancel);
        if (user is null)
        {
            return IdentityErrors.SessionInvalid;
        }

        if (user.Role == UserRole.Admin)
        {
            return IdentityErrors.AdminCannotCreateTenant;
        }

        // Người tạo là người giữ tài khoản (thường là người quản lý hợp đồng), không nhất thiết là người đại diện pháp luật:
        // vẫn phải xác minh danh tính để biết ai thao tác, còn người đại diện thì nhập theo giấy ĐKKD.
        if (await identityChecker.GetVerifiedFullNameAsync(userId, cancel) is null)
        {
            return IdentityErrors.IdentityNotVerifiedForTenant;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        Tenant tenant = Tenant.Create(
            request.Name,
            request.TaxCode,
            request.Address,
            request.ContactEmail,
            user.Id,
            now,
            request.RepresentativeName,
            request.RepresentativeTitle,
            request.Phone,
            request.RepresentativeEmail,
            signatory,
            registration);

        Membership ownerMembership = Membership.Create(tenant.Id, user.Id, TenantRole.TenantOwner, now);
        await tenants.AddTenantWithOwnerAsync(tenant, ownerMembership, cancel);

        await subscriptionProvisioner.ProvisionTrialSubscriptionAsync(tenant.Id, now, cancel);

        return await IssueTenantSessionAsync(user, sessionId, tenant, TenantRole.TenantOwner, now, cancel);
    }

    public async Task<Result<IReadOnlyList<TenantDto>>> GetMyTenantsAsync(Guid userId, CancellationToken cancel)
    {
        IReadOnlyList<UserTenantMembership> memberships = await tenants.GetUserTenantsAsync(userId, cancel);
        return memberships
            .Select(item => ToTenantDto(item.Tenant, item.Membership.Role))
            .ToList();
    }

    public async Task<Result<TenantDto>> GetCurrentTenantAsync(Guid tenantId, Guid userId, CancellationToken cancel)
    {
        Tenant? tenant = await tenants.FindByIdAsync(tenantId, cancel);
        if (tenant is null)
        {
            return IdentityErrors.TenantNotFound;
        }

        Membership? membership = await tenants.FindMembershipAsync(tenantId, userId, cancel);
        return membership is null ? IdentityErrors.TenantAccessDenied : ToTenantDto(tenant, membership.Role);
    }

    public async Task<Result<TenantDto>> UpdateCurrentTenantAsync(
        Guid tenantId,
        Guid actorUserId,
        UpdateTenantRequestDto request,
        CancellationToken cancel)
    {
        Tenant? tenant = await tenants.FindByIdAsync(tenantId, cancel);
        if (tenant is null)
        {
            return IdentityErrors.TenantNotFound;
        }

        Membership? membership = await tenants.FindMembershipAsync(tenantId, actorUserId, cancel);
        if (membership is null || membership.Role != TenantRole.TenantOwner)
        {
            return IdentityErrors.TenantAccessDenied;
        }

        Tenant.BusinessRegistration registration = new(request.FirstRegisteredOn, request.LicenseIssuedOn, request.LicenseIssuedBy, request.LicenseNumber);
        if (Tenant.ValidateRegistration(registration, DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime)) is { } registrationError)
        {
            return registrationError;
        }

        Result updateResult = tenant.Update(
            request.Name,
            request.TaxCode,
            request.Address,
            request.ContactEmail,
            request.Phone,
            request.RepresentativeName,
            request.RepresentativeTitle,
            request.RepresentativeEmail,
            SignatoryOf(request.SignatorySameAsRepresentative, request.SignatoryName, request.SignatoryTitle, request.SignatoryEmail, request.SignatoryAuthorization),
            registration);

        if (updateResult.IsFailure)
        {
            return updateResult.Error;
        }

        await tenants.SaveChangesAsync(cancel);

        await auditLogger.LogAsync(
            tenantId,
            actorUserId,
            "Tenant.Updated",
            "Tenant",
            tenantId.ToString(),
            request,
            cancel);

        return ToTenantDto(tenant, membership.Role);
    }

    public async Task<Result<AuthResponseDto>> SwitchTenantAsync(
        Guid userId,
        Guid sessionId,
        Guid targetTenantId,
        CancellationToken cancel)
    {
        User? user = await users.FindByIdAsync(userId, cancel);
        if (user is null)
        {
            return IdentityErrors.SessionInvalid;
        }

        IReadOnlyList<UserTenantMembership> memberships = await tenants.GetUserTenantsAsync(userId, cancel);
        UserTenantMembership? target = memberships.FirstOrDefault(item => item.Tenant.Id == targetTenantId);
        if (target is null)
        {
            return IdentityErrors.TenantNotFound;
        }

        if (target.Tenant.Status == TenantStatus.Locked)
        {
            return IdentityErrors.TenantLocked;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        await UpdateSessionActiveTenantAsync(sessionId, target.Tenant.Id, now, cancel);

        AccessTokenDto access = tokenIssuer.Issue(
            user.Id,
            sessionId,
            user.Role,
            new TenantClaimContext(target.Tenant.Id, target.Membership.Role, target.Tenant.Status));

        return new AuthResponseDto(
            access.AccessToken,
            access.ExpiresAt,
            user.ToProfileDto(
                memberships, target.Tenant.Id, avatarUrl: mediaSigner.CreateAvatarUrl(user, timeProvider.GetUtcNow())));
    }

    private async Task<TenantSessionResponseDto> IssueTenantSessionAsync(
        User user,
        Guid sessionId,
        Tenant tenant,
        TenantRole role,
        DateTimeOffset now,
        CancellationToken cancel)
    {
        await UpdateSessionActiveTenantAsync(sessionId, tenant.Id, now, cancel);

        IReadOnlyList<UserTenantMembership> memberships = await tenants.GetUserTenantsAsync(user.Id, cancel);
        AccessTokenDto access = tokenIssuer.Issue(
            user.Id,
            sessionId,
            user.Role,
            new TenantClaimContext(tenant.Id, role, tenant.Status));

        return new TenantSessionResponseDto(
            ToTenantDto(tenant, role),
            access.AccessToken,
            access.ExpiresAt,
            user.ToProfileDto(
                memberships, tenant.Id, avatarUrl: mediaSigner.CreateAvatarUrl(user, timeProvider.GetUtcNow())));
    }

    private async Task UpdateSessionActiveTenantAsync(
        Guid sessionId,
        Guid tenantId,
        DateTimeOffset now,
        CancellationToken cancel)
    {
        RefreshToken? activeRefresh = await refreshTokens.FindActiveBySessionIdAsync(sessionId, now, cancel);
        if (activeRefresh is not null)
        {
            activeRefresh.SetActiveTenant(tenantId);
            await refreshTokens.SaveChangesAsync(cancel);
        }
    }

    public async Task<Result<TenantDto>> SetApprovalRuleAsync(
        Guid tenantId,
        Guid actorUserId,
        ApprovalRuleRequestDto request,
        CancellationToken cancel)
    {
        Tenant? tenant = await tenants.FindByIdAsync(tenantId, cancel);
        if (tenant is null)
        {
            return IdentityErrors.TenantNotFound;
        }

        Membership? membership = await tenants.FindMembershipAsync(tenantId, actorUserId, cancel);
        User? actor = await users.FindByIdAsync(actorUserId, cancel);
        if (membership is null || membership.Role != TenantRole.TenantOwner || actor is null)
        {
            return IdentityErrors.TenantAccessDenied;
        }

        IReadOnlyList<ApproverDto> approvers = request.Approvers ?? [];
        if (request.Threshold is not null &&
            approvers.Any(a => string.Equals(a.Email?.Trim(), actor.Email, StringComparison.OrdinalIgnoreCase)))
        {
            return IdentityErrors.ApproverIsAccountHolder;
        }

        Result result = tenant.SetApprovalRule(
            request.Threshold,
            approvers.Select(a => new Tenant.Approver(a.FullName, a.Title, a.Email)).ToList());
        if (result.IsFailure)
        {
            return result.Error;
        }

        await tenants.SaveChangesAsync(cancel);
        await auditLogger.LogAsync(tenantId, actorUserId, "Tenant.ApprovalRuleUpdated", "Tenant", tenantId.ToString(), request, cancel);
        return ToTenantDto(tenant, membership.Role);
    }

    private static TenantDto ToTenantDto(Tenant tenant, TenantRole role) => new(
        tenant.Id,
        tenant.Name,
        tenant.TaxCode,
        tenant.Address,
        tenant.ContactEmail,
        tenant.Status.ToString(),
        role.ToString(),
        tenant.CreatedAt,
        tenant.RepresentativeName,
        tenant.RepresentativeTitle,
        tenant.Phone,
        tenant.VerificationStatus.ToString(),
        tenant.VerificationRejectReason,
        tenant.RepresentativeEmail,
        tenant.SignatorySameAsRepresentative,
        tenant.SignatoryName,
        tenant.SignatoryTitle,
        tenant.SignatoryEmail,
        tenant.SignatoryAuthorization,
        tenant.ApprovalThreshold,
        tenant.Approvers.Select(a => new ApproverDto(a.FullName, a.Title, a.Email)).ToList(),
        tenant.FirstRegisteredOn,
        tenant.LicenseIssuedOn,
        tenant.LicenseIssuedBy,
        tenant.LicenseNumber);

    /// <summary>Trùng người đại diện thì không có người ký riêng, các trường người ký client gửi kèm bị bỏ qua.</summary>
    private static Tenant.Signatory? SignatoryOf(bool sameAsRepresentative, string? name, string? title, string? email, string? authorization) =>
        sameAsRepresentative ? null : new Tenant.Signatory(name, title, email, authorization);
}
