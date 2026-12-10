using TrustSign.Common;

namespace TrustSign.Application.Modules.Pki;

public interface IPkiService
{
    /// <summary>Chứng thư Root CA (DER) để người dùng cài vào Adobe Reader làm gốc tin cậy.</summary>
    Task<byte[]> GetRootCertificateAsync(CancellationToken cancel);

    /// <summary>Số chứng thư đã cấp và đã thu hồi, cho thống kê nền tảng (RPT-02).</summary>
    Task<(int Issued, int Revoked)> CountCertificatesAsync(CancellationToken cancel);

    /// <summary>Thông tin CA nội bộ và các chứng thư đã cấp, mới nhất trước, cho trang quản trị (F14).</summary>
    Task<CertificateListDto> ListCertificatesAsync(CancellationToken cancel);

    /// <summary>Quản trị viên thu hồi chứng thư của một lượt ký (F14).</summary>
    Task<Result> RevokeAsync(Guid adminId, string serialNumber, string reason, CancellationToken cancel);
}

public sealed record CertificateAuthorityDto(string RootName, string IssuingName, string Algorithm);

public sealed record IssuedCertificateDto(
    string Serial,
    string Subject,
    string SubjectEmail,
    Guid TenantId,
    DateTimeOffset ValidFrom,
    DateTimeOffset ValidTo,
    bool Revoked,
    string? RevokeReason);

public sealed record CertificateListDto(CertificateAuthorityDto Authority, IReadOnlyList<IssuedCertificateDto> Items);
