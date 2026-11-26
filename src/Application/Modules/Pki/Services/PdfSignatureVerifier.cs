using iText.Bouncycastle.X509;
using iText.Commons.Bouncycastle.Cert;
using iText.Kernel.Pdf;
using iText.Signatures;
using Microsoft.Extensions.Logging;
using Org.BouncyCastle.Asn1.X509;
using Org.BouncyCastle.Pkix;
using Org.BouncyCastle.Utilities.Collections;
using Org.BouncyCastle.X509;
using Org.BouncyCastle.X509.Store;
using TrustSign.Domain.Entities.Pki;
using TrustSign.Domain.IRepositories.Pki;

namespace TrustSign.Application.Modules.Pki;

/// <summary>
/// Đọc và kiểm chữ ký PAdES trong PDF (F12): toàn vẹn nội dung, chuỗi chứng thư về Root CA nội bộ, trạng thái thu hồi.
/// </summary>
internal sealed class PdfSignatureVerifier(
    InternalCertificateAuthority authority,
    IPkiRepository repository,
    ILogger<PdfSignatureVerifier> logger) : IPdfSignatureVerifier
{
    private sealed record Raw(string Field, X509Certificate Cert, X509Certificate[] Chain, DateTimeOffset SignedAt, bool Covers, bool Integrity);

    public async Task<IReadOnlyList<PdfSignatureInfo>> InspectAsync(byte[] pdf, CancellationToken cancel)
    {
        List<Raw> raws;
        try
        {
            raws = ReadSignatures(pdf);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Không đọc được chữ ký trong file PDF");
            return [];
        }

        if (raws.Count == 0)
        {
            return [];
        }

        (CaKeyPair root, _) = await authority.GetAsync(cancel);
        List<string> serials = raws.Select(r => r.Cert.SerialNumber.ToString(16)).ToList();
        Dictionary<string, IssuedCertificate> issued = (await repository.ListIssuedBySerialsAsync(serials, cancel))
            .ToDictionary(c => c.SerialNumber, StringComparer.Ordinal);

        return raws.Select(r => new PdfSignatureInfo(
                r.Field,
                Attribute(r.Cert.SubjectDN, X509Name.CN) ?? r.Cert.SubjectDN.ToString(),
                Email(r.Cert),
                Attribute(r.Cert.IssuerDN, X509Name.CN) ?? r.Cert.IssuerDN.ToString(),
                r.Cert.SerialNumber.ToString(16),
                r.SignedAt,
                r.Covers,
                r.Integrity,
                ChainsTo(r.Cert, r.Chain, root.Certificate, r.SignedAt),
                issued.GetValueOrDefault(r.Cert.SerialNumber.ToString(16))?.IsRevoked == true,
                issued.GetValueOrDefault(r.Cert.SerialNumber.ToString(16))?.ContractId))
            .ToList();
    }

    private static List<Raw> ReadSignatures(byte[] pdf)
    {
        using PdfDocument doc = new(new PdfReader(new MemoryStream(pdf)));
        SignatureUtil util = new(doc);
        List<Raw> result = [];
        foreach (string name in util.GetSignatureNames())
        {
            PdfPKCS7 pkcs7 = util.ReadSignatureData(name);
            X509Certificate cert = ((X509CertificateBC)pkcs7.GetSigningCertificate()).GetCertificate();
            X509Certificate[] chain = pkcs7.GetSignCertificateChain()
                .Select(c => ((X509CertificateBC)c).GetCertificate())
                .ToArray();

            bool integrity;
            try
            {
                integrity = pkcs7.VerifySignatureIntegrityAndAuthenticity();
            }
            catch (Exception)
            {
                integrity = false;
            }

            DateTime signDate = pkcs7.GetSignDate();
            result.Add(new Raw(
                name,
                cert,
                chain,
                new DateTimeOffset(DateTime.SpecifyKind(signDate.ToUniversalTime(), DateTimeKind.Utc)),
                util.SignatureCoversWholeDocument(name),
                integrity));
        }

        return result;
    }

    /// <summary>Dựng đường chứng thư PKIX từ chứng thư người ký về Root CA nội bộ, tại thời điểm ký.</summary>
    private static bool ChainsTo(X509Certificate signer, X509Certificate[] chain, X509Certificate root, DateTimeOffset at)
    {
        try
        {
            PkixBuilderParameters parameters = new(new HashSet<TrustAnchor> { new(root, null) }, new X509CertStoreSelector { Certificate = signer })
            {
                IsRevocationEnabled = false,
                Date = at.UtcDateTime,
            };
            parameters.AddStoreCert(CollectionUtilities.CreateStore(chain.Append(signer).ToList()));
            new PkixCertPathBuilder().Build(parameters);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static string? Attribute(X509Name name, Org.BouncyCastle.Asn1.DerObjectIdentifier oid) =>
        name.GetValueList(oid).FirstOrDefault();

    private static string? Email(X509Certificate cert)
    {
        foreach (IList<object> entry in cert.GetSubjectAlternativeNames() ?? [])
        {
            if (entry.Count >= 2 && entry[0] is int tag && tag == GeneralName.Rfc822Name)
            {
                return entry[1]?.ToString();
            }
        }

        return Attribute(cert.SubjectDN, X509Name.EmailAddress);
    }
}
