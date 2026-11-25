namespace TrustSign.Application.Modules.Pki;

/// <summary>Một chữ ký PAdES đọc ra từ file PDF và kết quả kiểm của nó.</summary>
public sealed record PdfSignatureInfo(
    string FieldName,
    string SignerName,
    string? SignerEmail,
    string Issuer,
    string SerialNumber,
    DateTimeOffset SignedAt,
    bool CoversWholeDocument,
    bool IntegrityValid,
    bool TrustedChain,
    bool Revoked)
{
    /// <summary>Nội dung không bị sửa sau khi ký, chứng thư nối về Root CA của Chữ Tín và chưa bị thu hồi.</summary>
    public bool Valid => IntegrityValid && TrustedChain && !Revoked;
}

public interface IPdfSignatureVerifier
{
    /// <summary>Liệt kê và kiểm mọi chữ ký trong file theo thứ tự ký. File không đọc được thì trả danh sách rỗng.</summary>
    Task<IReadOnlyList<PdfSignatureInfo>> InspectAsync(byte[] pdf, CancellationToken cancel);
}
