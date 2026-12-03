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

/// <summary>Một lượt ký PAdES: ảnh và vị trí chữ ký, thứ tự ô ký dưới tiêu đề, tên trường và khóa ký của lượt này.</summary>
public sealed record PadesSignRequest(
    SignatureStamp Stamp,
    int Slot,
    string FieldName,
    TrustSign.Application.Modules.Pki.SigningCredential Credential,
    string Reason);

public interface IContractPdfGenerator
{
    /// <summary>
    /// Kết xuất nội dung văn bản hợp đồng (đã điền biến) thành file PDF chuẩn A4 có tiếng Việt Unicode bằng iText 9 (F22, TC19).
    /// </summary>
    byte[] RenderTemplateToPdf(string title, string contractCode, string renderedContent, DateTimeOffset now);

    /// <summary>
    /// Chuẩn bị bản gốc trước chữ ký đầu tiên (vẽ cột ĐẠI DIỆN BÊN A/B cho PDF mẫu cũ). Trả lại nguyên bản nếu không cần.
    /// </summary>
    byte[] PrepareForSigning(byte[] originalPdf);

    /// <summary>
    /// Nối một chữ ký PAdES-B-B vào bản PDF của lượt trước (append mode), kèm hình hiển thị là ảnh chữ ký tay
    /// đặt đúng ô ký. Chữ ký của các lượt trước giữ nguyên hiệu lực.
    /// </summary>
    byte[] SignPades(byte[] pdf, PadesSignRequest request);

    /// <summary>Ảnh chữ ký có đọc được thành ảnh thật không (đúng chữ ký PNG chứ không chỉ đúng vài byte đầu).</summary>
    bool IsDecodableImage(byte[] image);
}
