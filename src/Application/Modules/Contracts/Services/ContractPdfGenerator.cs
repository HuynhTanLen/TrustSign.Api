using iText.IO.Image;
using iText.Kernel.Colors;
using iText.Kernel.Font;
using iText.Kernel.Geom;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas;
using iText.Kernel.Pdf.Canvas.Parser;
using iText.Kernel.Pdf.Canvas.Parser.Data;
using iText.Kernel.Pdf.Canvas.Parser.Listener;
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
            // Tiêu đề đi liền khu vực ký: thiếu chỗ thì cả hai sang trang mới, để chữ ký luôn nằm ngay dưới tiêu đề này.
            doc.Add(new Paragraph(SignatureHeader)
                .SetFontSize(9.5f)
                .SetFontColor(TextMuted)
                .SetKeepWithNext(true)
                .SimulateBold());
            doc.Add(new Div().SetHeight(SignatureZoneHeight).SetKeepTogether(true));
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

    private const string SignatureHeader = "XÁC NHẬN CHỮ KÝ ĐIỆN TỬ CỦA CÁC BÊN THAM GIA";
    private const float SignatureZoneHeight = 150f;
    private const float SlotWidth = 175f;
    private const float SlotHeight = 55f;
    private const float SlotGap = 12f;
    private const float PageLeftMargin = 55f;

    /// <summary>Vị trí tiêu đề khu vực ký trong PDF do hệ thống tự dựng: trang chứa nó và đường cơ sở của dòng chữ.</summary>
    private sealed record SignatureHeaderPosition(int Page, float BaselineY);

    private sealed class HeaderFinder : IEventListener
    {
        public float? BaselineY { get; private set; }

        public void EventOccurred(IEventData data, EventType type)
        {
            if (BaselineY is null && data is TextRenderInfo info && info.GetText().Contains("XÁC NHẬN CHỮ KÝ", StringComparison.Ordinal))
            {
                BaselineY = info.GetBaseline().GetStartPoint().Get(1);
            }
        }

        public ICollection<EventType> GetSupportedEvents() => [EventType.RENDER_TEXT];
    }

    private static SignatureHeaderPosition? FindSignatureHeader(PdfDocument pdf)
    {
        // Tiêu đề nằm ở cuối văn bản nên tìm từ trang cuối trở lên.
        for (int page = pdf.GetNumberOfPages(); page >= 1; page--)
        {
            HeaderFinder finder = new();
            new PdfCanvasProcessor(finder).ProcessPageContent(pdf.GetPage(page));
            if (finder.BaselineY is { } y)
            {
                return new SignatureHeaderPosition(page, y);
            }
        }

        return null;
    }

    /// <summary>Ô thứ <paramref name="slot"/> ngay dưới tiêu đề: hai ô mỗi hàng, hàng sau nằm dưới hàng trước.</summary>
    private static (int Page, Rectangle Box) SlotBelowHeader(SignatureHeaderPosition header, int slot)
    {
        float x = PageLeftMargin + ((slot % 2) * (SlotWidth + 25f));
        float top = header.BaselineY - 10f - ((slot / 2) * (SlotHeight + SlotGap));
        return (header.Page, new Rectangle(x, Math.Max(top - SlotHeight, 25f), SlotWidth, SlotHeight));
    }

    public byte[] ApplySignatures(byte[] originalPdf, IReadOnlyList<SignatureStamp> stamps)
    {
        using MemoryStream output = new();
        using (PdfReader reader = new(new MemoryStream(originalPdf)))
        using (PdfWriter writer = new(output))
        using (PdfDocument pdf = new(reader, writer))
        {
            PdfFont font = VietnamesePdfFontProvider.CreateFont();

            // PDF do hệ thống dựng có tiêu đề khu vực ký: đặt chữ ký ngay dưới đó thay vì tin tọa độ giao diện, vì giao diện
            // tính trên bản xem trước HTML nên lệch với chỗ chữ thật nằm trong PDF. PDF tải lên không có tiêu đề này thì dùng
            // tọa độ người dùng đã đặt.
            SignatureHeaderPosition? header = FindSignatureHeader(pdf);
            int slot = 0;
            foreach (SignatureStamp stamp in stamps.Where(s => s.Width > 0 && s.Height > 0))
            {
                if (header is null)
                {
                    DrawStamp(pdf, font, stamp, stamp.PageNumber, ScaleToPage(pdf, stamp));
                }
                else
                {
                    (int page, Rectangle box) = SlotBelowHeader(header, slot++);
                    DrawStamp(pdf, font, stamp, page, box);
                }
            }
        }

        return output.ToArray();
    }

    private static Rectangle ScaleToPage(PdfDocument pdf, SignatureStamp stamp)
    {
        Rectangle size = pdf.GetPage(Math.Clamp(stamp.PageNumber, 1, pdf.GetNumberOfPages())).GetPageSize();
        float sx = size.GetWidth() / DesignWidth;
        float sy = size.GetHeight() / DesignHeight;
        return new Rectangle(size.GetLeft() + (stamp.X * sx), size.GetBottom() + (stamp.Y * sy), stamp.Width * sx, stamp.Height * sy);
    }

    private static void DrawStamp(PdfDocument pdf, PdfFont font, SignatureStamp stamp, int pageNumber, Rectangle box)
    {
        // Người điều phối giữ ô cho bên đối tác nên số trang có thể vượt tài liệu: kẹp vào trang cuối thay vì ném lỗi.
        PdfPage page = pdf.GetPage(Math.Clamp(pageNumber, 1, pdf.GetNumberOfPages()));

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
