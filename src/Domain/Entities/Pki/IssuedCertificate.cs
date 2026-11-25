namespace TrustSign.Domain.Entities.Pki;

/// <summary>
/// Chứng thư Issuing CA cấp cho một lượt ký (F14). Chỉ lưu phần công khai: khóa bí mật của người ký bị bỏ ngay sau khi ký.
/// </summary>
public sealed class IssuedCertificate
{
    private IssuedCertificate()
    {
    }

    public Guid Id { get; private set; }

    /// <summary>Số serial dạng hex chữ thường, khớp với số serial đọc ra từ chữ ký trong PDF.</summary>
    public string SerialNumber { get; private set; } = null!;

    public Guid TenantId { get; private set; }

    public Guid ContractId { get; private set; }

    public Guid SignerId { get; private set; }

    public string SubjectName { get; private set; } = null!;

    public string Email { get; private set; } = null!;

    public byte[] CertificateDer { get; private set; } = null!;

    public DateTimeOffset NotBefore { get; private set; }

    public DateTimeOffset NotAfter { get; private set; }

    public DateTimeOffset IssuedAt { get; private set; }

    public DateTimeOffset? RevokedAt { get; private set; }

    public string? RevokeReason { get; private set; }

    public bool IsRevoked => RevokedAt is not null;

    public static IssuedCertificate Create(
        string serialNumber,
        Guid tenantId,
        Guid contractId,
        Guid signerId,
        string subjectName,
        string email,
        byte[] certificateDer,
        DateTimeOffset notBefore,
        DateTimeOffset notAfter,
        DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(now),
        SerialNumber = serialNumber,
        TenantId = tenantId,
        ContractId = contractId,
        SignerId = signerId,
        SubjectName = subjectName,
        Email = email,
        CertificateDer = certificateDer,
        NotBefore = notBefore,
        NotAfter = notAfter,
        IssuedAt = now,
    };

    /// <summary>Thu hồi; gọi lại trên chứng thư đã thu hồi thì giữ nguyên lần đầu.</summary>
    public void Revoke(string reason, DateTimeOffset now)
    {
        if (RevokedAt is not null)
        {
            return;
        }

        RevokedAt = now;
        RevokeReason = reason.Trim();
    }
}
