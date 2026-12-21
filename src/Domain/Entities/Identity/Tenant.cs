using TrustSign.Common;
using TrustSign.Common.Enums;
using TrustSign.Common.Errors;
using TrustSign.Common.Validation;

namespace TrustSign.Domain.Entities.Identity;

public sealed class Tenant
{
    private Tenant()
    {
    }

    public Guid Id { get; private set; }

    public string Name { get; private set; } = null!;

    public string? TaxCode { get; private set; }

    public string? Address { get; private set; }

    public string? ContactEmail { get; private set; }

    public string? RepresentativeName { get; private set; }

    public string? RepresentativeTitle { get; private set; }

    /// <summary>Email người đại diện pháp luật (thường là giám đốc): người ký Bên A mặc định, không cần tài khoản.</summary>
    public string? RepresentativeEmail { get; private set; }

    /// <summary>
    /// Người ký hợp đồng mặc định trùng người đại diện pháp luật. False khi người ký là người được ủy quyền: khi đó bốn trường
    /// Signatory* bắt buộc; true thì chúng để null.
    /// </summary>
    public bool SignatorySameAsRepresentative { get; private set; } = true;

    public string? SignatoryName { get; private set; }

    public string? SignatoryTitle { get; private set; }

    public string? SignatoryEmail { get; private set; }

    /// <summary>Căn cứ ủy quyền, chữ tự do, ví dụ "Giấy ủy quyền số 01/2026/UQ ngày 02/12/2026".</summary>
    public string? SignatoryAuthorization { get; private set; }

    public string? Phone { get; private set; }

    /// <summary>Ngày đăng ký doanh nghiệp lần đầu trên giấy chứng nhận ĐKKD.</summary>
    public DateOnly? FirstRegisteredOn { get; private set; }

    /// <summary>Ngày cấp của lần đăng ký thay đổi gần nhất; null nếu chưa thay đổi lần nào.</summary>
    public DateOnly? LicenseIssuedOn { get; private set; }

    public string? LicenseIssuedBy { get; private set; }

    public const int MaxLicenseIssuedByLength = 200;

    /// <summary>Số giấy chứng nhận ĐKKD (thường trùng mã số thuế).</summary>
    public string? LicenseNumber { get; private set; }

    public const int MaxLicenseNumberLength = 50;

    /// <summary>Ngưỡng giá trị hợp đồng (đồng) từ đó phải qua người duyệt trước người ký Bên A; null là không có quy tắc.</summary>
    public long? ApprovalThreshold { get; private set; }

    /// <summary>Người duyệt bắt buộc khi đạt ngưỡng (trưởng phòng, pháp chế...), duyệt qua email + OTP, không cần tài khoản.</summary>
    public List<Approver> Approvers { get; private set; } = [];

    public TenantStatus Status { get; private set; }

    /// <summary>Lý do quản trị viên khóa doanh nghiệp (F14); null khi đang hoạt động.</summary>
    public string? LockReason { get; private set; }

    public DateTimeOffset? LockedAt { get; private set; }

    public Guid CreatedByUserId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public TenantVerificationStatus VerificationStatus { get; private set; }

    public DateTimeOffset? VerificationSubmittedAt { get; private set; }

    public DateTimeOffset? VerifiedAt { get; private set; }

    public string? VerificationRejectReason { get; private set; }

    /// <summary>Khóa file giấy đăng ký kinh doanh (đã mã hóa) trong kho Media; null khi chưa nộp.</summary>
    public string? BusinessLicenseKey { get; private set; }

    public static string BusinessLicenseKeyFor(Guid tenantId) => $"tenants/{tenantId:D}/verification/business-license.bin";

    public static Tenant Create(
        string name,
        string? taxCode,
        string? address,
        string? contactEmail,
        Guid createdByUserId,
        DateTimeOffset now,
        string? representativeName = null,
        string? representativeTitle = null,
        string? phone = null,
        string? representativeEmail = null,
        Signatory? signatory = null,
        BusinessRegistration? registration = null) => new Tenant
    {
        Id = Guid.CreateVersion7(now),
        Name = name.Trim(),
        TaxCode = string.IsNullOrWhiteSpace(taxCode) ? null : taxCode.Trim(),
        Address = string.IsNullOrWhiteSpace(address) ? null : address.Trim(),
        ContactEmail = string.IsNullOrWhiteSpace(contactEmail) ? null : User.NormalizeEmail(contactEmail),
        RepresentativeName = string.IsNullOrWhiteSpace(representativeName) ? null : representativeName.Trim(),
        RepresentativeTitle = string.IsNullOrWhiteSpace(representativeTitle) ? null : representativeTitle.Trim(),
        RepresentativeEmail = string.IsNullOrWhiteSpace(representativeEmail) ? null : User.NormalizeEmail(representativeEmail),
        Phone = string.IsNullOrWhiteSpace(phone) ? null : phone.Trim(),
        Status = TenantStatus.Active,
        VerificationStatus = TenantVerificationStatus.Unverified,
        CreatedByUserId = createdByUserId,
        CreatedAt = now
    }.WithSignatory(signatory).WithRegistration(registration);

    /// <summary>Người ký do người dùng nhập; null nghĩa là trùng người đại diện.</summary>
    public sealed record Signatory(string? Name, string? Title, string? Email, string? Authorization);

    public const int MaxSignatoryAuthorizationLength = 200;

    /// <summary>Thông tin trên giấy chứng nhận ĐKKD do người dùng nhập; mọi trường đều tùy chọn.</summary>
    public sealed record BusinessRegistration(DateOnly? FirstRegisteredOn, DateOnly? IssuedOn, string? IssuedBy, string? Number = null);

    /// <summary>Ngày không ở tương lai, ngày cấp không trước ngày đăng ký lần đầu, nơi cấp không quá dài.</summary>
    public static Error? ValidateRegistration(BusinessRegistration? registration, DateOnly today)
    {
        if (registration is null)
        {
            return null;
        }

        bool invalid =
            registration.FirstRegisteredOn > today ||
            registration.IssuedOn > today ||
            registration.IssuedOn < registration.FirstRegisteredOn ||
            registration.IssuedBy?.Trim().Length > MaxLicenseIssuedByLength ||
            registration.Number?.Trim().Length > MaxLicenseNumberLength;
        return invalid ? IdentityErrors.InvalidBusinessRegistration : null;
    }

    private Tenant WithRegistration(BusinessRegistration? registration)
    {
        FirstRegisteredOn = registration?.FirstRegisteredOn;
        LicenseIssuedOn = registration?.IssuedOn;
        LicenseIssuedBy = string.IsNullOrWhiteSpace(registration?.IssuedBy) ? null : registration.IssuedBy.Trim();
        LicenseNumber = string.IsNullOrWhiteSpace(registration?.Number) ? null : registration.Number.Trim();
        return this;
    }

    public sealed record Approver(string FullName, string Title, string Email);

    public const int MaxApprovers = 3;

    /// <summary>
    /// Đặt quy tắc duyệt theo giá trị. Ngưỡng null tắt quy tắc. Người duyệt không được là người ký của doanh nghiệp
    /// (duyệt chéo: người kiểm tra khác người quyết định); kiểm "khác tài khoản soạn" nằm ở tầng dịch vụ vì cần email người dùng.
    /// </summary>
    public Result SetApprovalRule(long? threshold, IReadOnlyList<Approver> approvers)
    {
        if (threshold is null)
        {
            ApprovalThreshold = null;
            Approvers = [];
            return Result.Success();
        }

        List<Approver> cleaned = approvers
            .Select(a => new Approver(a.FullName?.Trim() ?? "", a.Title?.Trim() ?? "", a.Email?.Trim() ?? ""))
            .ToList();
        if (threshold < 0 || cleaned.Count is 0 or > MaxApprovers ||
            cleaned.Any(a => a.FullName.Length is 0 or > 100 || a.Title.Length > 100 || !EmailValidator.IsValid(a.Email)) ||
            cleaned.Select(a => User.NormalizeEmail(a.Email)).Distinct().Count() != cleaned.Count)
        {
            return IdentityErrors.InvalidApprovalRule;
        }

        cleaned = cleaned.Select(a => a with { Email = User.NormalizeEmail(a.Email) }).ToList();
        if (cleaned.Any(a => a.Email == RepresentativeEmail || a.Email == SignatoryEmail))
        {
            return IdentityErrors.ApproverIsCompanySigner;
        }

        ApprovalThreshold = threshold;
        Approvers = cleaned;
        return Result.Success();
    }

    /// <summary>Kiểm người ký khi khác người đại diện: đủ họ tên, chức vụ, email hợp lệ và căn cứ ủy quyền.</summary>
    public static Error? ValidateSignatory(Signatory? signatory)
    {
        if (signatory is null)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(signatory.Name) || signatory.Name.Trim().Length > 100)
        {
            return IdentityErrors.InvalidSignatoryName;
        }

        if (string.IsNullOrWhiteSpace(signatory.Title) || signatory.Title.Trim().Length > 100)
        {
            return IdentityErrors.InvalidSignatoryTitle;
        }

        if (string.IsNullOrWhiteSpace(signatory.Email) || !EmailValidator.IsValid(signatory.Email))
        {
            return IdentityErrors.InvalidSignatoryEmail;
        }

        if (string.IsNullOrWhiteSpace(signatory.Authorization) || signatory.Authorization.Trim().Length > MaxSignatoryAuthorizationLength)
        {
            return IdentityErrors.InvalidSignatoryAuthorization;
        }

        return null;
    }

    private Tenant WithSignatory(Signatory? signatory)
    {
        SignatorySameAsRepresentative = signatory is null;
        SignatoryName = signatory?.Name?.Trim();
        SignatoryTitle = signatory?.Title?.Trim();
        SignatoryEmail = signatory is null ? null : User.NormalizeEmail(signatory.Email!);
        SignatoryAuthorization = signatory?.Authorization?.Trim();
        return this;
    }

    /// <summary>Nộp hồ sơ xác thực; hồ sơ bị từ chối được nộp lại, hồ sơ đang chờ hoặc đã duyệt thì không.</summary>
    public Result SubmitVerification(DateTimeOffset now)
    {
        if (VerificationStatus is TenantVerificationStatus.Pending or TenantVerificationStatus.Verified)
        {
            return TenantVerificationErrors.AlreadySubmitted;
        }

        if (string.IsNullOrWhiteSpace(TaxCode) ||
            string.IsNullOrWhiteSpace(Address) ||
            string.IsNullOrWhiteSpace(RepresentativeName))
        {
            return TenantVerificationErrors.ProfileIncomplete;
        }

        VerificationStatus = TenantVerificationStatus.Pending;
        VerificationSubmittedAt = now;
        VerificationRejectReason = null;
        BusinessLicenseKey = BusinessLicenseKeyFor(Id);
        return Result.Success();
    }

    public Result ApproveVerification(DateTimeOffset now)
    {
        if (VerificationStatus != TenantVerificationStatus.Pending)
        {
            return TenantVerificationErrors.NotPending;
        }

        VerificationStatus = TenantVerificationStatus.Verified;
        VerifiedAt = now;
        return Result.Success();
    }

    public Result RejectVerification(string? reason)
    {
        string trimmed = reason?.Trim() ?? string.Empty;
        if (trimmed.Length is 0 or > TenantVerificationErrors.MaxRejectReasonLength)
        {
            return TenantVerificationErrors.RejectReasonRequired;
        }

        if (VerificationStatus != TenantVerificationStatus.Pending)
        {
            return TenantVerificationErrors.NotPending;
        }

        VerificationStatus = TenantVerificationStatus.Rejected;
        VerificationRejectReason = trimmed;
        return Result.Success();
    }

    /// <summary>Quản trị viên khóa doanh nghiệp: lần cấp token sau, thành viên không còn quyền vào doanh nghiệp này.</summary>
    public Result Lock(string? reason, DateTimeOffset now)
    {
        string trimmed = reason?.Trim() ?? string.Empty;
        if (trimmed.Length is 0 or > AdminErrors.MaxLockReasonLength)
        {
            return AdminErrors.LockReasonRequired;
        }

        if (Status == TenantStatus.Locked)
        {
            return AdminErrors.AlreadyLocked;
        }

        Status = TenantStatus.Locked;
        LockReason = trimmed;
        LockedAt = now;
        return Result.Success();
    }

    public Result Unlock()
    {
        if (Status != TenantStatus.Locked)
        {
            return AdminErrors.NotLocked;
        }

        Status = TenantStatus.Active;
        LockReason = null;
        LockedAt = null;
        return Result.Success();
    }

    public Result Update(
        string name,
        string? taxCode,
        string? address,
        string? contactEmail,
        string? phone,
        string? representativeName,
        string? representativeTitle,
        string? representativeEmail = null,
        Signatory? signatory = null,
        BusinessRegistration? registration = null)
    {
        string trimmedName = name.Trim();
        if (string.IsNullOrWhiteSpace(trimmedName) || trimmedName.Length > 200)
        {
            return IdentityErrors.InvalidTenantName;
        }

        if (!string.IsNullOrWhiteSpace(taxCode) && !TaxCodeValidator.IsValid(taxCode))
        {
            return IdentityErrors.InvalidTaxCode;
        }

        if (!string.IsNullOrWhiteSpace(contactEmail) && !EmailValidator.IsValid(contactEmail))
        {
            return IdentityErrors.InvalidEmail;
        }

        if (!string.IsNullOrWhiteSpace(phone) && !PhoneValidator.IsValid(phone))
        {
            return IdentityErrors.InvalidPhoneNumber;
        }

        if (!string.IsNullOrWhiteSpace(representativeName) && representativeName.Trim().Length > 100)
        {
            return IdentityErrors.InvalidRepresentativeName;
        }

        if (!string.IsNullOrWhiteSpace(representativeTitle) && representativeTitle.Trim().Length > 100)
        {
            return IdentityErrors.InvalidRepresentativeTitle;
        }

        if (!string.IsNullOrWhiteSpace(representativeEmail) && !EmailValidator.IsValid(representativeEmail))
        {
            return IdentityErrors.InvalidRepresentativeEmail;
        }

        if (ValidateSignatory(signatory) is { } signatoryError)
        {
            return signatoryError;
        }

        // Đổi tên, mã số thuế hoặc người đại diện là đổi thông tin trên giấy ĐKKD: hồ sơ đã nộp hoặc đã duyệt không còn đúng.
        string? newTaxCode = string.IsNullOrWhiteSpace(taxCode) ? null : taxCode.Trim();
        string? newRepresentativeName = string.IsNullOrWhiteSpace(representativeName) ? null : representativeName.Trim();
        if (VerificationStatus is TenantVerificationStatus.Pending or TenantVerificationStatus.Verified &&
            (!string.Equals(Name, trimmedName, StringComparison.Ordinal) ||
             !string.Equals(TaxCode, newTaxCode, StringComparison.Ordinal) ||
             !string.Equals(RepresentativeName, newRepresentativeName, StringComparison.Ordinal)))
        {
            VerificationStatus = TenantVerificationStatus.Unverified;
            VerifiedAt = null;
            VerificationSubmittedAt = null;
        }

        Name = trimmedName;
        TaxCode = newTaxCode;
        Address = string.IsNullOrWhiteSpace(address) ? null : address.Trim();
        ContactEmail = string.IsNullOrWhiteSpace(contactEmail) ? null : User.NormalizeEmail(contactEmail);
        Phone = string.IsNullOrWhiteSpace(phone) ? null : phone.Trim();
        RepresentativeName = newRepresentativeName;
        RepresentativeTitle = string.IsNullOrWhiteSpace(representativeTitle) ? null : representativeTitle.Trim();
        RepresentativeEmail = string.IsNullOrWhiteSpace(representativeEmail) ? null : User.NormalizeEmail(representativeEmail);
        WithSignatory(signatory);
        WithRegistration(registration);
        return Result.Success();
    }
}
