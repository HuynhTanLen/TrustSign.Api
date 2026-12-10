using TrustSign.Domain.Entities.Pki;

namespace TrustSign.Domain.IRepositories.Pki;

public interface IPkiRepository
{
    Task<CertificateAuthority?> FindAuthorityAsync(string name, CancellationToken cancel);

    /// <summary>Thêm CA và lưu ngay, độc lập với giao dịch nghiệp vụ đang chạy.</summary>
    Task AddAuthorityAsync(CertificateAuthority authority, CancellationToken cancel);

    /// <summary>Chỉ thêm vào phiên làm việc; được lưu cùng lượt ký khi dịch vụ hợp đồng gọi SaveChanges.</summary>
    void AddIssued(IssuedCertificate certificate);

    Task<IssuedCertificate?> FindIssuedBySerialAsync(string serialNumber, CancellationToken cancel);

    Task<IReadOnlyList<IssuedCertificate>> ListIssuedBySerialsAsync(IReadOnlyCollection<string> serialNumbers, CancellationToken cancel);

    /// <summary>Chứng thư đã cấp, mới nhất trước, tối đa <paramref name="limit"/> bản.</summary>
    Task<IReadOnlyList<IssuedCertificate>> ListIssuedAsync(int limit, CancellationToken cancel);

    /// <summary>Số chứng thư đã cấp và số đã thu hồi (RPT-02).</summary>
    Task<(int Issued, int Revoked)> CountIssuedAsync(CancellationToken cancel);

    Task SaveChangesAsync(CancellationToken cancel);
}
