using iText.Commons.Bouncycastle.Cert;
using iText.Signatures;

namespace TrustSign.Application.Modules.Pki;

/// <summary>Người ký cần chứng thư cho một lượt ký. Danh tính đã được xác nhận bằng OTP trước khi gọi.</summary>
public sealed record SignerSubject(
    string FullName,
    string Email,
    string? Organization,
    Guid TenantId,
    Guid ContractId,
    Guid SignerId);

/// <summary>Khóa ký và chuỗi chứng thư (người ký → Issuing CA → Root CA) cho đúng một lượt ký.</summary>
public sealed record SigningCredential(IExternalSignature Signature, IX509Certificate[] Chain, string SerialNumber);

/// <summary>
/// Nguồn chứng thư cho chữ ký PAdES. Bản khóa luận dùng CA nội bộ; khi triển khai thật có thể thay bằng
/// dịch vụ ký số từ xa của một CA được cấp phép (NĐ 23/2025/NĐ-CP) mà không đổi luồng ký.
/// </summary>
public interface ISigningCertificateProvider
{
    /// <summary>Cấp chứng thư một lần cho lượt ký; bản ghi chứng thư được lưu cùng lần SaveChanges của lượt ký.</summary>
    Task<SigningCredential> IssueAsync(SignerSubject subject, CancellationToken cancel);
}
