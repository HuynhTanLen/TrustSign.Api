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
using iText.Layout.Borders;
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

            // Vùng đại diện các bên ký ở cuối văn bản: giữ toàn bộ khối ký đi liền nhau để không bị cắt ngang trang.
            Div signatureSection = new Div()
                .SetKeepTogether(true)
                .SetMarginTop(20);

            signatureSection.Add(new Paragraph(SignatureHeader)
                .SetTextAlignment(TextAlignment.CENTER)
                .SetFontSize(9f)
                .SetFontColor(TextMuted)
                .SetMarginBottom(8)
                .SimulateBold());

            Table partyTable = new Table(UnitValue.CreatePercentArray([1f, 1f]))
                .UseAllAvailableWidth()
                .SetMarginBottom(0);

            partyTable.AddCell(CreatePartyHeaderCell("ĐẠI DIỆN BÊN A"));
            partyTable.AddCell(CreatePartyHeaderCell("ĐẠI DIỆN BÊN B"));
            signatureSection.Add(partyTable);

            signatureSection.Add(new Div().SetHeight(SignatureZoneHeight));
            doc.Add(signatureSection);
        }

        return output.ToArray();
    }

    private static Cell CreatePartyHeaderCell(string title)
    {
        Cell cell = new Cell()
            .SetBorder(Border.NO_BORDER)
            .SetTextAlignment(TextAlignment.CENTER)
            .SetPadding(0);

        cell.Add(new Paragraph(title)
            .SetFontSize(10.5f)
            .SetFontColor(TextDark)
            .SetMarginBottom(1)
            .SimulateBold());

        cell.Add(new Paragraph("(Ký, ghi rõ họ tên)")
            .SetFontSize(8.5f)
            .SetFontColor(TextMuted)
            .SetMarginTop(0)
            .SetMarginBottom(0));

        return cell;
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
    private const float SignatureZoneHeight = 155f;
    private const float SlotWidth = 180f;
    private const float SlotHeight = 52f;
    private const float SlotGap = 22f;
    private const float PageLeftMargin = 55f;
    private const float PrintableWidth = DesignWidth - (PageLeftMargin * 2f);
    private const float PartyHeaderOffset = 40f;

    /// <summary>Vị trí tiêu đề khu vực ký trong PDF do hệ thống tự dựng: trang chứa nó và đường cơ sở của dòng chữ.</summary>
    private sealed record SignatureHeaderPosition(int Page, float BaselineY, bool HasPartyColumns);

    private sealed class HeaderFinder : IEventListener
    {
        public float? BaselineY { get; private set; }
        public bool HasPartyColumns { get; private set; }

        public void EventOccurred(IEventData data, EventType type)
        {
            if (data is not TextRenderInfo info)
            {
                return;
            }

            string text = info.GetText();
            if (BaselineY is null && text.Contains("XÁC NHẬN CHỮ KÝ", StringComparison.Ordinal))
            {
                BaselineY = info.GetBaseline().GetStartPoint().Get(1);
            }
            else if (text.Contains("ĐẠI DIỆN BÊN", StringComparison.Ordinal))
            {
                HasPartyColumns = true;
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
                return new SignatureHeaderPosition(page, y, finder.HasPartyColumns);
            }
        }

        return null;
    }

    private static void DrawPartyColumnHeaders(PdfDocument pdf, PdfFont font, SignatureHeaderPosition header)
    {
        PdfPage page = pdf.GetPage(Math.Clamp(header.Page, 1, pdf.GetNumberOfPages()));
        PdfCanvas canvas = new(page);
        float columnWidth = PrintableWidth / 2f;
        string[] titles = ["ĐẠI DIỆN BÊN A", "ĐẠI DIỆN BÊN B"];
        const string subtitle = "(Ký, ghi rõ họ tên)";

        for (int col = 0; col < 2; col++)
        {
            float centerX = PageLeftMargin + (col * columnWidth) + (columnWidth / 2f);
            string title = titles[col];
            float titleW = font.GetWidth(title, 10.5f);
            float subW = font.GetWidth(subtitle, 8.5f);

            canvas.SaveState()
                .BeginText()
                .SetFontAndSize(font, 10.5f)
                .SetFillColor(TextDark)
                .SetStrokeColor(TextDark)
                .SetLineWidth(0.3f)
                .SetTextRenderingMode(PdfCanvasConstants.TextRenderingMode.FILL_STROKE)
                .MoveText(centerX - (titleW / 2f), header.BaselineY - 18f)
                .ShowText(title)
                .EndText()
                .RestoreState();

            canvas.SaveState()
                .BeginText()
                .SetFontAndSize(font, 8.5f)
                .SetFillColor(TextMuted)
                .MoveText(centerX - (subW / 2f), header.BaselineY - 30f)
                .ShowText(subtitle)
                .EndText()
                .RestoreState();
        }

        canvas.Release();
    }

    /// <summary>Ô thứ <paramref name="slot"/> căn giữa ngay dưới cột ĐẠI DIỆN BÊN A (cột trái) hoặc ĐẠI DIỆN BÊN B (cột phải).</summary>
    private static (int Page, Rectangle Box) SlotBelowHeader(SignatureHeaderPosition header, int slot)
    {
        float columnWidth = PrintableWidth / 2f;
        int col = slot % 2;
        float columnCenterX = PageLeftMargin + (col * columnWidth) + (columnWidth / 2f);
        float x = columnCenterX - (SlotWidth / 2f);
        float top = header.BaselineY - PartyHeaderOffset - ((slot / 2) * (SlotHeight + SlotGap));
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

            // PDF do hệ thống dựng có tiêu đề khu vực ký: đặt chữ ký ngay dưới cột ĐẠI DIỆN BÊN A / B thay vì tin tọa độ
            // giao diện, vì giao diện tính trên bản xem trước HTML nên lệch với chỗ chữ thật nằm trong PDF. PDF tải lên
            // không có tiêu đề này thì dùng tọa độ người dùng đã đặt.
            SignatureHeaderPosition? header = FindSignatureHeader(pdf);
            if (header is not null && !header.HasPartyColumns)
            {
                DrawPartyColumnHeaders(pdf, font, header);
            }

            int slot = 0;
            foreach (SignatureStamp stamp in stamps.Where(s => s.Width > 0 && s.Height > 0))
            {
                if (header is null)
                {
                    DrawStamp(pdf, font, stamp, stamp.PageNumber, ScaleToPage(pdf, stamp), showSignerNameBelow: false);
                }
                else
                {
                    (int page, Rectangle box) = SlotBelowHeader(header, slot++);
                    DrawStamp(pdf, font, stamp, page, box, showSignerNameBelow: true);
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

    private static void DrawStamp(
        PdfDocument pdf,
        PdfFont font,
        SignatureStamp stamp,
        int pageNumber,
        Rectangle box,
        bool showSignerNameBelow)
    {
        // Người điều phối giữ ô cho bên đối tác nên số trang có thể vượt tài liệu: kẹp vào trang cuối thay vì ném lỗi.
        PdfPage page = pdf.GetPage(Math.Clamp(pageNumber, 1, pdf.GetNumberOfPages()));

        PdfCanvas canvas = new(page);
        const float captionHeight = 10f;
        if (stamp.SignaturePng is not null)
        {
            try
            {
                ImageData image = ImageDataFactory.Create(stamp.SignaturePng);
                float availW = Math.Max(box.GetWidth() - 10f, 1f);
                float availH = Math.Max(box.GetHeight() - captionHeight - 2f, 1f);
                float imgW = Math.Max(image.GetWidth(), 1f);
                float imgH = Math.Max(image.GetHeight(), 1f);
                float scale = Math.Min(availW / imgW, availH / imgH);
                float drawW = imgW * scale;
                float drawH = imgH * scale;
                float drawX = box.GetX() + ((box.GetWidth() - drawW) / 2f);
                float drawY = box.GetY() + captionHeight + ((availH - drawH) / 2f);
                canvas.AddImageFittedIntoRectangle(image, new Rectangle(drawX, drawY, drawW, drawH), false);
            }
            catch (Exception)
            {
                // Ảnh cũ trong kho không đọc được: giữ phần tên và giờ ký để vẫn thấy ai đã ký.
            }
        }

        string signedAt = stamp.SignedAt.ToOffset(VietnamOffset).ToString("dd/MM/yyyy HH:mm");
        string caption = $"Đã ký điện tử: {stamp.SignerName} · {signedAt}";
        const float captionFontSize = 6.5f;
        float captionWidth = font.GetWidth(caption, captionFontSize);
        float captionX = box.GetX() + Math.Max(2f, (box.GetWidth() - captionWidth) / 2f);

        canvas.SaveState()
            .SetStrokeColor(PrimaryBlue)
            .SetLineWidth(0.4f)
            .SetLineDash(3f, 2f, 0f)
            .Rectangle(box.GetX(), box.GetY(), box.GetWidth(), box.GetHeight())
            .Stroke()
            .BeginText()
            .SetFontAndSize(font, captionFontSize)
            .SetFillColor(TextMuted)
            .MoveText(captionX, box.GetY() + 2.5f)
            .ShowText(caption)
            .EndText()
            .RestoreState();

        if (showSignerNameBelow && !string.IsNullOrWhiteSpace(stamp.SignerName))
        {
            string fullName = stamp.SignerName.Trim();
            const float nameFontSize = 10f;
            float nameWidth = font.GetWidth(fullName, nameFontSize);
            float nameX = box.GetX() + Math.Max(0f, (box.GetWidth() - nameWidth) / 2f);
            float nameY = Math.Max(box.GetY() - 13.5f, 10f);

            canvas.SaveState()
                .BeginText()
                .SetFontAndSize(font, nameFontSize)
                .SetFillColor(TextDark)
                .SetStrokeColor(TextDark)
                .SetLineWidth(0.28f)
                .SetTextRenderingMode(PdfCanvasConstants.TextRenderingMode.FILL_STROKE)
                .MoveText(nameX, nameY)
                .ShowText(fullName)
                .EndText()
                .RestoreState();
        }

        canvas.Release();
    }

}
