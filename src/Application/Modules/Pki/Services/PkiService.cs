using TrustSign.Application.Modules.Audit;
using TrustSign.Common;
using TrustSign.Common.Errors;
using TrustSign.Domain.Entities.Pki;
using TrustSign.Domain.IRepositories.Pki;

namespace TrustSign.Application.Modules.Pki;

internal sealed class PkiService(
    InternalCertificateAuthority authority,
    IPkiRepository repository,
    IAuditLogger audit,
    TimeProvider timeProvider) : IPkiService
{
    public async Task<byte[]> GetRootCertificateAsync(CancellationToken cancel)
    {
        (CaKeyPair root, _) = await authority.GetAsync(cancel);
        return root.Certificate.GetEncoded();
    }

    public Task<(int Issued, int Revoked)> CountCertificatesAsync(CancellationToken cancel) =>
        repository.CountIssuedAsync(cancel);

    public async Task<Result> RevokeAsync(Guid adminId, string serialNumber, string reason, CancellationToken cancel)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            return PkiErrors.RevokeReasonRequired;
        }

        IssuedCertificate? cert = await repository.FindIssuedBySerialAsync(serialNumber.Trim().ToLowerInvariant(), cancel);
        if (cert is null)
        {
            return PkiErrors.CertificateNotFound;
        }

        if (cert.IsRevoked)
        {
            return Result.Success();
        }

        cert.Revoke(reason, timeProvider.GetUtcNow());
        // LogAsync lưu luôn thay đổi đang chờ, nên trạng thái thu hồi và sự kiện nhật ký được ghi cùng một lần.
        await audit.LogAsync(
            cert.TenantId,
            adminId,
            "pki.certificate_revoked",
            "contract",
            cert.ContractId.ToString(),
            new { cert.SerialNumber, cert.SubjectName, Reason = reason.Trim() },
            cancel);

        return Result.Success();
    }
}
