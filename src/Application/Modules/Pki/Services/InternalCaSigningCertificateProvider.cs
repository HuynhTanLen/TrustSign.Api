using iText.Bouncycastle.Crypto;
using iText.Bouncycastle.X509;
using iText.Commons.Bouncycastle.Cert;
using iText.Kernel.Crypto;
using iText.Signatures;
using Org.BouncyCastle.Asn1;
using Org.BouncyCastle.Asn1.X509;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Operators;
using Org.BouncyCastle.Math;
using Org.BouncyCastle.X509;
using Org.BouncyCastle.X509.Extension;
using TrustSign.Domain.Entities.Pki;
using TrustSign.Domain.IRepositories.Pki;

namespace TrustSign.Application.Modules.Pki;

/// <summary>
/// Cấp chứng thư một lần cho mỗi lượt ký từ Issuing CA nội bộ. Khóa bí mật của người ký chỉ sống trong bộ nhớ
/// đến khi ký xong, không được lưu ở đâu; database chỉ giữ chứng thư công khai để tra cứu và thu hồi.
/// </summary>
internal sealed class InternalCaSigningCertificateProvider(
    InternalCertificateAuthority authority,
    IPkiRepository repository,
    TimeProvider timeProvider) : ISigningCertificateProvider
{
    private static readonly TimeSpan Validity = TimeSpan.FromDays(365);

    public async Task<SigningCredential> IssueAsync(SignerSubject subject, CancellationToken cancel)
    {
        (CaKeyPair root, CaKeyPair issuing) = await authority.GetAsync(cancel);
        DateTimeOffset now = timeProvider.GetUtcNow();
        AsymmetricCipherKeyPair keys = InternalCertificateAuthority.GenerateRsaKeyPair();
        BigInteger serial = InternalCertificateAuthority.NewSerial();

        // Dựng DN theo từng thành phần thay vì chuỗi "CN=..., O=..." để dấu phẩy trong tên công ty không làm vỡ DN.
        List<DerObjectIdentifier> oids = [X509Name.C];
        List<string> values = ["VN"];
        if (!string.IsNullOrWhiteSpace(subject.Organization))
        {
            oids.Add(X509Name.O);
            values.Add(subject.Organization.Trim());
        }

        oids.Add(X509Name.CN);
        values.Add(subject.FullName.Trim());

        X509V3CertificateGenerator gen = new();
        gen.SetSerialNumber(serial);
        gen.SetIssuerDN(issuing.Certificate.SubjectDN);
        gen.SetSubjectDN(new X509Name(oids, values));
        gen.SetNotBefore(now.AddMinutes(-5).UtcDateTime);
        gen.SetNotAfter(now.Add(Validity).UtcDateTime);
        gen.SetPublicKey(keys.Public);
        gen.AddExtension(X509Extensions.BasicConstraints, true, new BasicConstraints(false));
        gen.AddExtension(X509Extensions.KeyUsage, true, new KeyUsage(KeyUsage.DigitalSignature | KeyUsage.NonRepudiation));
        gen.AddExtension(X509Extensions.SubjectAlternativeName, false, new GeneralNames(new GeneralName(GeneralName.Rfc822Name, subject.Email.Trim())));
        gen.AddExtension(X509Extensions.SubjectKeyIdentifier, false, X509ExtensionUtilities.CreateSubjectKeyIdentifier(keys.Public));
        gen.AddExtension(X509Extensions.AuthorityKeyIdentifier, false, X509ExtensionUtilities.CreateAuthorityKeyIdentifier(issuing.Certificate));
        X509Certificate cert = gen.Generate(new Asn1SignatureFactory("SHA256WITHRSA", issuing.PrivateKey, InternalCertificateAuthority.Random));

        string serialHex = serial.ToString(16);
        repository.AddIssued(IssuedCertificate.Create(
            serialHex,
            subject.TenantId,
            subject.ContractId,
            subject.SignerId,
            subject.FullName.Trim(),
            subject.Email.Trim(),
            cert.GetEncoded(),
            now.AddMinutes(-5),
            now.Add(Validity),
            now));

        IX509Certificate[] chain =
        [
            new X509CertificateBC(cert),
            new X509CertificateBC(issuing.Certificate),
            new X509CertificateBC(root.Certificate),
        ];

        return new SigningCredential(new PrivateKeySignature(new PrivateKeyBC(keys.Private), DigestAlgorithms.SHA256), chain, serialHex);
    }
}
