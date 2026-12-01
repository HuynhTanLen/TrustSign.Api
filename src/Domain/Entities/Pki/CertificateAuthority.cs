namespace TrustSign.Domain.Entities.Pki;

/// <summary>
/// Một CA nội bộ (Root hoặc Issuing) của Chữ Tín (F14). Khóa bí mật lưu đã mã hóa AES-256-GCM, không bao giờ ở dạng rõ trong database.
/// </summary>
public sealed class CertificateAuthority
{
    public const string RootName = "root";
    public const string IssuingName = "issuing";

    private CertificateAuthority()
    {
    }

    public Guid Id { get; private set; }

    /// <summary><see cref="RootName"/> hoặc <see cref="IssuingName"/>; mỗi tên chỉ một bản ghi.</summary>
    public string Name { get; private set; } = null!;

    /// <summary>Chứng thư X.509 dạng DER.</summary>
    public byte[] CertificateDer { get; private set; } = null!;

    /// <summary>Khóa bí mật PKCS#8 DER đã mã hóa.</summary>
    public byte[] EncryptedPrivateKey { get; private set; } = null!;

    public DateTimeOffset CreatedAt { get; private set; }

    public static CertificateAuthority Create(string name, byte[] certificateDer, byte[] encryptedPrivateKey, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(now),
        Name = name,
        CertificateDer = certificateDer,
        EncryptedPrivateKey = encryptedPrivateKey,
        CreatedAt = now,
    };
}
