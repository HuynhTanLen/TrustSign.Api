using Org.BouncyCastle.Asn1.X509;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Operators;
using Org.BouncyCastle.Math;
using Org.BouncyCastle.Pkcs;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.X509;
using Org.BouncyCastle.X509.Extension;
using TrustSign.Application.Modules.Media;
using TrustSign.Domain.Entities.Pki;
using TrustSign.Domain.IRepositories.Pki;

namespace TrustSign.Application.Modules.Pki;

/// <summary>Chứng thư và khóa bí mật của một CA đã giải mã, giữ trong bộ nhớ tiến trình.</summary>
internal sealed record CaKeyPair(X509Certificate Certificate, AsymmetricKeyParameter PrivateKey);

/// <summary>CA đã giải mã, giữ suốt vòng đời ứng dụng (đăng ký singleton) để không giải mã lại mỗi lượt ký.</summary>
internal sealed class CaKeyCache
{
    public SemaphoreSlim Gate { get; } = new(1, 1);

    public (CaKeyPair Root, CaKeyPair Issuing)? Value { get; set; }
}

/// <summary>
/// Root CA và Issuing CA nội bộ (SIG-01 đưa vào ứng dụng). Lần đầu cần dùng thì sinh cả hai và lưu khóa bí mật đã mã hóa;
/// các lần sau đọc từ database rồi giữ trong bộ nhớ.
/// </summary>
internal sealed class InternalCertificateAuthority(
    IPkiRepository repository,
    IMediaCipher cipher,
    TimeProvider timeProvider,
    CaKeyCache cache)
{

    internal static readonly SecureRandom Random = new();

    public async Task<(CaKeyPair Root, CaKeyPair Issuing)> GetAsync(CancellationToken cancel)
    {
        if (cache.Value is { } hit)
        {
            return hit;
        }

        await cache.Gate.WaitAsync(cancel);
        try
        {
            if (cache.Value is { } again)
            {
                return again;
            }

            CertificateAuthority? rootRow = await repository.FindAuthorityAsync(CertificateAuthority.RootName, cancel);
            CertificateAuthority? issuingRow = await repository.FindAuthorityAsync(CertificateAuthority.IssuingName, cancel);

            (CaKeyPair Root, CaKeyPair Issuing) pair = rootRow is not null && issuingRow is not null
                ? (Load(rootRow), Load(issuingRow))
                : await CreateAsync(cancel);

            cache.Value = pair;
            return pair;
        }
        finally
        {
            cache.Gate.Release();
        }
    }

    internal static AsymmetricCipherKeyPair GenerateRsaKeyPair()
    {
        RsaKeyPairGenerator generator = new();
        generator.Init(new KeyGenerationParameters(Random, 2048));
        return generator.GenerateKeyPair();
    }

    /// <summary>Số serial ngẫu nhiên dương 127 bit, đủ để không trùng mà không cần bộ đếm dùng chung.</summary>
    internal static BigInteger NewSerial() => new(127, Random);

    private CaKeyPair Load(CertificateAuthority row) => new(
        new X509Certificate(row.CertificateDer),
        PrivateKeyFactory.CreateKey(cipher.Decrypt(row.EncryptedPrivateKey)));

    private async Task<(CaKeyPair Root, CaKeyPair Issuing)> CreateAsync(CancellationToken cancel)
    {
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;

        AsymmetricCipherKeyPair rootKeys = GenerateRsaKeyPair();
        X509Name rootDn = new("C=VN, O=Chu Tin TrustSign, CN=Chu Tin Root CA");
        X509V3CertificateGenerator rootGen = new();
        rootGen.SetSerialNumber(NewSerial());
        rootGen.SetIssuerDN(rootDn);
        rootGen.SetSubjectDN(rootDn);
        rootGen.SetNotBefore(now.AddMinutes(-5));
        rootGen.SetNotAfter(now.AddYears(20));
        rootGen.SetPublicKey(rootKeys.Public);
        rootGen.AddExtension(X509Extensions.BasicConstraints, true, new BasicConstraints(1));
        rootGen.AddExtension(X509Extensions.KeyUsage, true, new KeyUsage(KeyUsage.KeyCertSign | KeyUsage.CrlSign));
        rootGen.AddExtension(X509Extensions.SubjectKeyIdentifier, false, X509ExtensionUtilities.CreateSubjectKeyIdentifier(rootKeys.Public));
        X509Certificate rootCert = rootGen.Generate(new Asn1SignatureFactory("SHA256WITHRSA", rootKeys.Private, Random));

        AsymmetricCipherKeyPair issuingKeys = GenerateRsaKeyPair();
        X509V3CertificateGenerator issuingGen = new();
        issuingGen.SetSerialNumber(NewSerial());
        issuingGen.SetIssuerDN(rootDn);
        issuingGen.SetSubjectDN(new X509Name("C=VN, O=Chu Tin TrustSign, CN=Chu Tin Issuing CA 1"));
        issuingGen.SetNotBefore(now.AddMinutes(-5));
        issuingGen.SetNotAfter(now.AddYears(10));
        issuingGen.SetPublicKey(issuingKeys.Public);
        issuingGen.AddExtension(X509Extensions.BasicConstraints, true, new BasicConstraints(0));
        issuingGen.AddExtension(X509Extensions.KeyUsage, true, new KeyUsage(KeyUsage.KeyCertSign | KeyUsage.CrlSign));
        issuingGen.AddExtension(X509Extensions.SubjectKeyIdentifier, false, X509ExtensionUtilities.CreateSubjectKeyIdentifier(issuingKeys.Public));
        issuingGen.AddExtension(X509Extensions.AuthorityKeyIdentifier, false, X509ExtensionUtilities.CreateAuthorityKeyIdentifier(rootCert));
        X509Certificate issuingCert = issuingGen.Generate(new Asn1SignatureFactory("SHA256WITHRSA", rootKeys.Private, Random));

        DateTimeOffset createdAt = timeProvider.GetUtcNow();
        await repository.AddAuthorityAsync(Seal(CertificateAuthority.RootName, rootCert, rootKeys.Private, createdAt), cancel);
        await repository.AddAuthorityAsync(Seal(CertificateAuthority.IssuingName, issuingCert, issuingKeys.Private, createdAt), cancel);

        return (new CaKeyPair(rootCert, rootKeys.Private), new CaKeyPair(issuingCert, issuingKeys.Private));
    }

    private CertificateAuthority Seal(string name, X509Certificate cert, AsymmetricKeyParameter privateKey, DateTimeOffset now) =>
        CertificateAuthority.Create(
            name,
            cert.GetEncoded(),
            cipher.Encrypt(PrivateKeyInfoFactory.CreatePrivateKeyInfo(privateKey).GetEncoded()),
            now);
}
