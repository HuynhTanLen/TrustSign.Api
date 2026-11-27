namespace TrustSign.Application.Modules.Pki;

/// <summary>
/// Một chữ ký PAdES đọc ra từ file PDF và kết quả kiểm của nó. <see cref="ContractId"/> là hợp đồng mà chứng thư
/// được cấp cho (tra theo số serial), null nếu chứng thư không do CA Chữ Tín cấp. <see cref="PagesChangedAfter"/> chỉ xét
/// ở chữ ký cuối: phần nối sau nó có làm trang hiển thị khác đi không (false nếu chỉ đổi thông tin file).
/// </summary>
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
    bool Revoked,
    Guid? ContractId,
    bool PagesChangedAfter)
{
    /// <summary>Nội dung không bị sửa sau khi ký, chứng thư nối về Root CA của Chữ Tín và chưa bị thu hồi.</summary>
    public bool Valid => IntegrityValid && TrustedChain && !Revoked;
}

public interface IPdfSignatureVerifier
{
    /// <summary>Liệt kê và kiểm mọi chữ ký trong file theo thứ tự ký. File không đọc được thì trả danh sách rỗng.</summary>
    Task<IReadOnlyList<PdfSignatureInfo>> InspectAsync(byte[] pdf, CancellationToken cancel);
}
