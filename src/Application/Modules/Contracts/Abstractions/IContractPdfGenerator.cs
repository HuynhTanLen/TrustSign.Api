namespace TrustSign.Application.Modules.Contracts;

/// <summary>Một chữ ký cần đóng lên PDF: vị trí ô ký (điểm PDF, gốc ở góc dưới trái trang A4 595×842) và ảnh chữ ký.</summary>
public sealed record SignatureStamp(
    int PageNumber,
    float X,
    float Y,
    float Width,
    float Height,
    string SignerName,
    DateTimeOffset SignedAt,
    byte[]? SignaturePng);

public interface IContractPdfGenerator
{
    /// <summary>
    /// Kết xuất nội dung văn bản hợp đồng (đã điền biến) thành file PDF chuẩn A4 có tiếng Việt Unicode bằng iText 9 (F22, TC19).
    /// </summary>
    byte[] RenderTemplateToPdf(string title, string contractCode, string renderedContent, DateTimeOffset now);

    /// <summary>
    /// Đóng chữ ký của những người đã ký lên bản PDF gốc (tên và giờ ký ngay trong ô ký). Số trang giữ nguyên.
    /// Luôn dựng lại từ bản gốc nên ký lại sau lỗi không bị đóng hai lần.
    /// </summary>
    byte[] ApplySignatures(byte[] originalPdf, IReadOnlyList<SignatureStamp> stamps);

    /// <summary>Ảnh chữ ký có đọc được thành ảnh thật không (đúng chữ ký PNG chứ không chỉ đúng vài byte đầu).</summary>
    bool IsDecodableImage(byte[] image);
}
