using Org.BouncyCastle.Asn1.X509;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.X509;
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

    // shortcut: trả tối đa 500 chứng thư mới nhất, không phân trang; thêm phân trang khi số lượt ký vượt mức này.
    private const int ListLimit = 500;

    public async Task<CertificateListDto> ListCertificatesAsync(CancellationToken cancel)
    {
        (CaKeyPair root, CaKeyPair issuing) = await authority.GetAsync(cancel);
        int keyBits = ((RsaKeyParameters)issuing.Certificate.GetPublicKey()).Modulus.BitLength;
        CertificateAuthorityDto ca = new(CommonName(root.Certificate), CommonName(issuing.Certificate), $"RSA-{keyBits} / {issuing.Certificate.SigAlgName}");

        IReadOnlyList<IssuedCertificate> issued = await repository.ListIssuedAsync(ListLimit, cancel);
        return new CertificateListDto(ca, issued
            .Select(c => new IssuedCertificateDto(c.SerialNumber, c.SubjectName, c.Email, c.TenantId, c.NotBefore, c.NotAfter, c.IsRevoked, c.RevokeReason))
            .ToList());
    }

    private static string CommonName(X509Certificate certificate) =>
        certificate.SubjectDN.GetValueList(X509Name.CN).FirstOrDefault() ?? certificate.SubjectDN.ToString();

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
