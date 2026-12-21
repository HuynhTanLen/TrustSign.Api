namespace TrustSign.Application.Modules.Identity;

public sealed record CreateTenantRequestDto(
    string Name,
    string? TaxCode = null,
    string? Address = null,
    string? ContactEmail = null,
    string? RepresentativeName = null,
    string? RepresentativeTitle = null,
    string? Phone = null,
    string? RepresentativeEmail = null,
    bool SignatorySameAsRepresentative = true,
    string? SignatoryName = null,
    string? SignatoryTitle = null,
    string? SignatoryEmail = null,
    string? SignatoryAuthorization = null,
    DateOnly? FirstRegisteredOn = null,
    DateOnly? LicenseIssuedOn = null,
    string? LicenseIssuedBy = null,
    string? LicenseNumber = null);

public sealed record UpdateTenantRequestDto(
    string Name,
    string? TaxCode = null,
    string? Address = null,
    string? ContactEmail = null,
    string? Phone = null,
    string? RepresentativeName = null,
    string? RepresentativeTitle = null,
    string? RepresentativeEmail = null,
    bool SignatorySameAsRepresentative = true,
    string? SignatoryName = null,
    string? SignatoryTitle = null,
    string? SignatoryEmail = null,
    string? SignatoryAuthorization = null,
    DateOnly? FirstRegisteredOn = null,
    DateOnly? LicenseIssuedOn = null,
    string? LicenseIssuedBy = null,
    string? LicenseNumber = null);

public sealed record TenantDto(
    Guid Id,
    string Name,
    string? TaxCode,
    string? Address,
    string? ContactEmail,
    string Status,
    string Role,
    DateTimeOffset CreatedAt,
    string? RepresentativeName = null,
    string? RepresentativeTitle = null,
    string? Phone = null,
    string VerificationStatus = "Unverified",
    string? VerificationRejectReason = null,
    string? RepresentativeEmail = null,
    bool SignatorySameAsRepresentative = true,
    string? SignatoryName = null,
    string? SignatoryTitle = null,
    string? SignatoryEmail = null,
    string? SignatoryAuthorization = null,
    long? ApprovalThreshold = null,
    IReadOnlyList<ApproverDto>? Approvers = null,
    DateOnly? FirstRegisteredOn = null,
    DateOnly? LicenseIssuedOn = null,
    string? LicenseIssuedBy = null,
    string? LicenseNumber = null);

public sealed record ApproverDto(string FullName, string Title, string Email);

/// <summary>Quy tắc duyệt theo giá trị hợp đồng; <paramref name="Threshold"/> null là tắt quy tắc.</summary>
public sealed record ApprovalRuleRequestDto(long? Threshold, IReadOnlyList<ApproverDto>? Approvers);

public sealed record TenantSessionResponseDto(
    TenantDto Tenant,
    string AccessToken,
    DateTimeOffset ExpiresAt,
    UserProfileDto User);
