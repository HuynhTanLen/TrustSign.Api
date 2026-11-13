using iText.IO.Image;
using iText.Kernel.Colors;
using iText.Kernel.Font;
using iText.Kernel.Geom;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;
using iText.Layout;
using iText.Layout.Element;
using iText.Layout.Properties;
using TrustSign.Application.Shared.Pdf;

namespace TrustSign.Application.Modules.Contracts;

internal sealed class ContractPdfGenerator : IContractPdfGenerator
{
    private static readonly Color PrimaryBlue = new DeviceRgb(31, 95, 168);
    private static readonly Color TextDark = new DeviceRgb(31, 35, 40);
    private static readonly Color TextMuted = new DeviceRgb(100, 110, 125);

    public byte[] RenderTemplateToPdf(string title, string contractCode, string renderedContent, DateTimeOffset now)
    {
        using MemoryStream output = new();
        using (PdfWriter writer = new(output))
        using (PdfDocument pdf = new(writer))
        using (Document doc = new(pdf, PageSize.A4))
        {
            PdfFont font = VietnamesePdfFontProvider.CreateFont();
            doc.SetFont(font);
            doc.SetMargins(50, 55, 50, 55);

            // Quốc hiệu & Tiêu ngữ
            doc.Add(new Paragraph("CỘNG HÒA XÃ HỘI CHỦ NGHĨA VIỆT NAM")
                .SetTextAlignment(TextAlignment.CENTER)
                .SetFontSize(11)
                .SetFontColor(TextDark)
                .SimulateBold());

            doc.Add(new Paragraph("Độc lập - Tự do - Hạnh phúc")
                .SetTextAlignment(TextAlignment.CENTER)
                .SetFontSize(10)
                .SetFontColor(TextDark)
                .SetMarginBottom(16));

            // Tiêu đề & Mã hợp đồng
            doc.Add(new Paragraph(title.Trim().ToUpperInvariant())
                .SetTextAlignment(TextAlignment.CENTER)
                .SetFontSize(14)
                .SetFontColor(PrimaryBlue)
                .SimulateBold());

            doc.Add(new Paragraph($"Số: {contractCode} · Ngày lập: {now:dd/MM/yyyy}")
                .SetTextAlignment(TextAlignment.CENTER)
                .SetFontSize(9.5f)
                .SetFontColor(TextMuted)
                .SetMarginBottom(18));

            // Nội dung hợp đồng từ mẫu đã điền biến
            string normalized = renderedContent.Replace("\r\n", "\n").Replace('\r', '\n');
            string[] lines = normalized.Split('\n');
            foreach (string line in lines)
            {
                string trimmedLine = line.Trim();
                if (trimmedLine.Equals("CỘNG HÒA XÃ HỘI CHỦ NGHĨA VIỆT NAM", StringComparison.OrdinalIgnoreCase) ||
                    trimmedLine.Equals("Độc lập - Tự do - Hạnh phúc", StringComparison.OrdinalIgnoreCase) ||
                    trimmedLine.Equals(title.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (string.IsNullOrWhiteSpace(line))
                {
                    doc.Add(new Paragraph(" ").SetFontSize(6));
                    continue;
                }

                Paragraph p = new Paragraph(line.TrimEnd())
                    .SetFontSize(11)
                    .SetFontColor(TextDark)
                    .SetMultipliedLeading(1.35f)
                    .SetMarginBottom(6);

                if (trimmedLine.StartsWith("ĐIỀU ", StringComparison.OrdinalIgnoreCase) ||
                    trimmedLine.StartsWith("I.", StringComparison.OrdinalIgnoreCase) ||
                    trimmedLine.StartsWith("II.", StringComparison.OrdinalIgnoreCase))
                {
                    p.SimulateBold();
                }

                doc.Add(p);
            }

            // Vùng đại diện các bên ký ở cuối văn bản
            doc.Add(new Paragraph(" ").SetMarginBottom(18));
            doc.Add(new Paragraph("XÁC NHẬN CHỮ KÝ ĐIỆN TỬ CỦA CÁC BÊN THAM GIA")
                .SetFontSize(9.5f)
                .SetFontColor(TextMuted)
                .SimulateBold());
        }

        return output.ToArray();
    }

    // Tọa độ ô ký do giao diện tính trên khổ A4 (595×842); PDF tải lên có khổ khác thì co giãn theo tỷ lệ trang.
    private const float DesignWidth = 595f;
    private const float DesignHeight = 842f;
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

    public bool IsDecodableImage(byte[] image)
    {
        try
        {
            return ImageDataFactory.Create(image) is not null;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public byte[] ApplySignatures(byte[] originalPdf, IReadOnlyList<SignatureStamp> stamps)
    {
        using MemoryStream output = new();
        using (PdfReader reader = new(new MemoryStream(originalPdf)))
        using (PdfWriter writer = new(output))
        using (PdfDocument pdf = new(reader, writer))
        {
            PdfFont font = VietnamesePdfFontProvider.CreateFont();
            foreach (SignatureStamp stamp in stamps.Where(s => s.Width > 0 && s.Height > 0))
            {
                DrawStamp(pdf, font, stamp);
            }

        }

        return output.ToArray();
    }

    private static void DrawStamp(PdfDocument pdf, PdfFont font, SignatureStamp stamp)
    {
        // Người điều phối giữ ô cho bên đối tác nên số trang có thể vượt tài liệu: kẹp vào trang cuối thay vì ném lỗi.
        PdfPage page = pdf.GetPage(Math.Clamp(stamp.PageNumber, 1, pdf.GetNumberOfPages()));
        Rectangle size = page.GetPageSize();
        float sx = size.GetWidth() / DesignWidth;
        float sy = size.GetHeight() / DesignHeight;
        Rectangle box = new(size.GetLeft() + (stamp.X * sx), size.GetBottom() + (stamp.Y * sy), stamp.Width * sx, stamp.Height * sy);

        PdfCanvas canvas = new(page);
        const float captionHeight = 9f;
        if (stamp.SignaturePng is not null)
        {
            try
            {
                ImageData image = ImageDataFactory.Create(stamp.SignaturePng);
                Rectangle imageBox = new(box.GetX(), box.GetY() + captionHeight, box.GetWidth(), Math.Max(box.GetHeight() - captionHeight, 1));
                canvas.AddImageFittedIntoRectangle(image, imageBox, false);
            }
            catch (Exception)
            {
                // Ảnh cũ trong kho không đọc được: giữ phần tên và giờ ký để vẫn thấy ai đã ký.
            }
        }

        string signedAt = stamp.SignedAt.ToOffset(VietnamOffset).ToString("dd/MM/yyyy HH:mm");
        canvas.SaveState()
            .SetStrokeColor(PrimaryBlue)
            .SetLineWidth(0.5f)
            .Rectangle(box.GetX(), box.GetY(), box.GetWidth(), box.GetHeight())
            .Stroke()
            .BeginText()
            .SetFontAndSize(font, 6.5f)
            .SetFillColor(TextMuted)
            .MoveText(box.GetX() + 2, box.GetY() + 2)
            .ShowText($"Đã ký điện tử: {stamp.SignerName} · {signedAt}")
            .EndText()
            .RestoreState();
        canvas.Release();
    }

}
