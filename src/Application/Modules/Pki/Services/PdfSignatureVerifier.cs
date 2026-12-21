using System.Security.Cryptography;
using System.Text;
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
    private sealed record Raw(string Field, X509Certificate Cert, X509Certificate[] Chain, DateTimeOffset SignedAt, bool Covers, bool Integrity, bool PagesChanged);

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

        List<PdfSignatureInfo> infos = raws.Select(r => new PdfSignatureInfo(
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
                issued.GetValueOrDefault(r.Cert.SerialNumber.ToString(16))?.ContractId,
                r.PagesChanged))
            .ToList();

        // Chẩn đoán "đã bị can thiệp": cho biết chữ ký hỏng ở toàn vẹn hay ở chuỗi tin cậy, kèm giờ ký và hạn chứng thư.
        for (int i = 0; i < raws.Count; i++)
        {
            logger.LogInformation(
                "Chữ ký {Field}: toàn vẹn={Integrity}, chuỗi tin cậy={Trusted}, giờ ký={SignedAt:o}, chứng thư hiệu lực {NotBefore:o} đến {NotAfter:o}",
                raws[i].Field,
                infos[i].IntegrityValid,
                infos[i].TrustedChain,
                infos[i].SignedAt,
                raws[i].Cert.NotBefore,
                raws[i].Cert.NotAfter);
        }

        return infos;
    }

    private static List<Raw> ReadSignatures(byte[] pdf)
    {
        using PdfDocument doc = new(new PdfReader(new MemoryStream(pdf)));
        SignatureUtil util = new(doc);
        List<Raw> result = [];
        IList<string> names = util.GetSignatureNames();
        foreach (string name in names)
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
                integrity,
                name == names[^1] && !util.SignatureCoversWholeDocument(name) && PagesDiffer(util.ExtractRevision(name), doc)));
        }

        return result;
    }

    // shortcut: chỉ so bản lúc ký cuối với bản hiện tại; thay đổi chen giữa hai chữ ký chưa xét, cần khi cho phép ký ngoài hệ thống.
    private static bool PagesDiffer(Stream signedRevision, PdfDocument current)
    {
        try
        {
            using PdfDocument signed = new(new PdfReader(signedRevision));
            return VisibleFingerprint(signed) != VisibleFingerprint(current);
        }
        catch (Exception)
        {
            return true;
        }
    }

    /// <summary>
    /// Mã băm mọi thứ quyết định trang trông ra sao: nội dung, font, ảnh, ghi chú của từng trang và lớp ẩn/hiện.
    /// So theo giá trị chứ không theo số đối tượng, nên lưu lại mà không đổi gì nhìn thấy được thì mã không đổi.
    /// </summary>
    private static string VisibleFingerprint(PdfDocument doc)
    {
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        HashSet<PdfObject> seen = new(ReferenceEqualityComparer.Instance);

        void Write(string text) => hash.AppendData(Encoding.UTF8.GetBytes(text + "\n"));

        void Walk(PdfObject? value)
        {
            switch (value)
            {
                case null:
                    Write("null");
                    break;
                case PdfDictionary dictionary:
                    if (!seen.Add(dictionary))
                    {
                        Write("seen");
                        break;
                    }

                    // /Parent và /P trỏ ngược lên cây trang, đi theo sẽ lan sang cả tài liệu.
                    foreach (PdfName key in dictionary.KeySet()
                                 .Where(k => !PdfName.Parent.Equals(k) && !PdfName.P.Equals(k))
                                 .OrderBy(k => k.GetValue(), StringComparer.Ordinal))
                    {
                        Write(key.GetValue());
                        Walk(dictionary.Get(key));
                    }

                    if (dictionary is PdfStream stream)
                    {
                        hash.AppendData(stream.GetBytes(false) ?? []);
                    }

                    Write("end");
                    break;
                case PdfArray array:
                    Write("[" + array.Size());
                    for (int i = 0; i < array.Size(); i++)
                    {
                        Walk(array.Get(i));
                    }

                    break;
                default:
                    Write(value.ToString() ?? string.Empty);
                    break;
            }
        }

        Write("pages " + doc.GetNumberOfPages());
        for (int page = 1; page <= doc.GetNumberOfPages(); page++)
        {
            Walk(doc.GetPage(page).GetPdfObject());
        }

        PdfDictionary catalog = doc.GetCatalog().GetPdfObject();
        Walk(catalog.Get(PdfName.OCProperties));
        Walk(catalog.GetAsDictionary(PdfName.AcroForm)?.Get(PdfName.NeedAppearances));
        return Convert.ToHexString(hash.GetHashAndReset());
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
