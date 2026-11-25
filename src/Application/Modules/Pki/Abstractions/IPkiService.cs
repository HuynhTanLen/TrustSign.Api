using TrustSign.Common;

namespace TrustSign.Application.Modules.Pki;

public interface IPkiService
{
    /// <summary>Chứng thư Root CA (DER) để người dùng cài vào Adobe Reader làm gốc tin cậy.</summary>
    Task<byte[]> GetRootCertificateAsync(CancellationToken cancel);

    /// <summary>Quản trị viên thu hồi chứng thư của một lượt ký (F14).</summary>
    Task<Result> RevokeAsync(Guid adminId, string serialNumber, string reason, CancellationToken cancel);
}
