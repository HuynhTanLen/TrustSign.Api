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
using iText.Forms.Form.Element;
using iText.Signatures;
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
                    trimmedLine.StartsWith("II.", StringComparison.OrdinalIgnoreCase) ||
                    trimmedLine.StartsWith("III.", StringComparison.OrdinalIgnoreCase))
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

    public byte[] PrepareForSigning(byte[] originalPdf)
    {
        // Chỉ PDF hệ thống dựng theo mẫu cũ (có tiêu đề mà chưa có cột ĐẠI DIỆN BÊN A/B) cần vẽ thêm. Việc này làm
        // trước chữ ký đầu tiên: sau khi đã có chữ ký thì mọi thay đổi nội dung trang đều làm chữ ký trước báo đã bị sửa.
        using (PdfDocument probe = new(new PdfReader(new MemoryStream(originalPdf))))
        {
            SignatureHeaderPosition? found = FindSignatureHeader(probe);
            if (found is null || found.HasPartyColumns)
            {
                return originalPdf;
            }
        }

        using MemoryStream output = new();
        using (PdfDocument pdf = new(new PdfReader(new MemoryStream(originalPdf)), new PdfWriter(output)))
        {
            DrawPartyColumnHeaders(pdf, VietnamesePdfFontProvider.CreateFont(), FindSignatureHeader(pdf)!);
        }

        return output.ToArray();
    }

    public byte[] SignPades(byte[] pdf, PadesSignRequest request)
    {
        SignatureStamp stamp = request.Stamp;
        int pageNumber;
        Rectangle box;
        bool showName;
        using (PdfDocument probe = new(new PdfReader(new MemoryStream(pdf))))
        {
            // PDF do hệ thống dựng có tiêu đề khu vực ký: đặt chữ ký ngay dưới cột ĐẠI DIỆN BÊN A / B thay vì tin tọa độ
            // giao diện, vì giao diện tính trên bản xem trước HTML nên lệch với chỗ chữ thật nằm trong PDF. PDF tải lên
            // không có tiêu đề này thì dùng tọa độ người dùng đã đặt.
            SignatureHeaderPosition? header = FindSignatureHeader(probe);
            if (header is not null)
            {
                (pageNumber, box) = SlotBelowHeader(header, request.Slot);
                showName = true;
            }
            else
            {
                // Người điều phối giữ ô cho bên đối tác nên số trang có thể vượt tài liệu: kẹp vào trang cuối.
                pageNumber = Math.Clamp(stamp.PageNumber, 1, probe.GetNumberOfPages());
                box = stamp.Width > 0 && stamp.Height > 0 ? ScaleToPage(probe, stamp) : new Rectangle(0, 0, 0, 0);
                showName = false;
            }
        }

        bool visible = box.GetWidth() > 0 && box.GetHeight() > 0;
        // Họ tên in ngay dưới khung nên trường chữ ký kéo dài xuống thêm một dòng để chứa nó.
        Rectangle fieldRect = visible && showName
            ? new Rectangle(box.GetX(), box.GetY() - NameLineHeight, box.GetWidth(), box.GetHeight() + NameLineHeight)
            : box;

        SignerProperties properties = new SignerProperties()
            .SetFieldName(request.FieldName)
            .SetPageNumber(pageNumber)
            .SetPageRect(fieldRect)
            .SetReason(request.Reason)
            .SetLocation("Chữ Tín (TrustSign)")
            .SetSignatureCreator("Chữ Tín (TrustSign)")
            .SetClaimedSignDate(stamp.SignedAt.UtcDateTime);
        if (visible)
        {
            properties.SetSignatureAppearance(BuildAppearance(request.FieldName, stamp, box, showName));
        }

        using MemoryStream output = new();
        // Append mode: nối chữ ký thành một revision mới ở cuối file, không đụng các byte mà chữ ký trước đã bảo vệ.
        PdfSigner signer = new(new PdfReader(new MemoryStream(pdf)), output, new StampingProperties().UseAppendMode());
        signer.SetSignerProperties(properties);
        // CryptoStandard.CADES: chữ ký PAdES-B-B (SubFilter ETSI.CAdES.detached, có thuộc tính signing-certificate-v2).
        signer.SignDetached(
            request.Credential.Signature,
            request.Credential.Chain,
            crlList: null,
            ocspClient: null,
            tsaClient: null,
            estimatedSize: 16_384,
            PdfSigner.CryptoStandard.CADES);

        return output.ToArray();
    }

    private const float NameLineHeight = 16f;

    private static Rectangle ScaleToPage(PdfDocument pdf, SignatureStamp stamp)
    {
        Rectangle size = pdf.GetPage(Math.Clamp(stamp.PageNumber, 1, pdf.GetNumberOfPages())).GetPageSize();
        float sx = size.GetWidth() / DesignWidth;
        float sy = size.GetHeight() / DesignHeight;
        return new Rectangle(size.GetLeft() + (stamp.X * sx), size.GetBottom() + (stamp.Y * sy), stamp.Width * sx, stamp.Height * sy);
    }

    /// <summary>Hình hiển thị của chữ ký: khung nét đứt chứa ảnh chữ ký tay và dòng "Đã ký điện tử", họ tên in dưới khung.</summary>
    private static SignatureFieldAppearance BuildAppearance(string fieldName, SignatureStamp stamp, Rectangle box, bool showName)
    {
        PdfFont font = VietnamesePdfFontProvider.CreateFont();
        const float captionHeight = 10f;
        string signedAt = stamp.SignedAt.ToOffset(VietnamOffset).ToString("dd/MM/yyyy HH:mm");

        Div frame = new Div()
            .SetHeight(box.GetHeight())
            .SetWidth(box.GetWidth())
            .SetBorder(new DashedBorder(PrimaryBlue, 0.4f))
            .SetMargin(0)
            .SetPadding(0);

        float imageAreaHeight = Math.Max(box.GetHeight() - captionHeight - 3f, 1f);
        Div imageArea = new Div().SetHeight(imageAreaHeight).SetMargin(0).SetPadding(0)
            .SetVerticalAlignment(VerticalAlignment.MIDDLE);
        if (stamp.SignaturePng is not null)
        {
            try
            {
                Image image = new Image(ImageDataFactory.Create(stamp.SignaturePng))
                    .ScaleToFit(Math.Max(box.GetWidth() - 10f, 1f), Math.Max(imageAreaHeight - 2f, 1f))
                    .SetHorizontalAlignment(HorizontalAlignment.CENTER);
                imageArea.Add(image);
            }
            catch (Exception)
            {
                // Ảnh cũ trong kho không đọc được: giữ phần tên và giờ ký để vẫn thấy ai đã ký.
            }
        }

        frame.Add(imageArea);
        frame.Add(new Paragraph($"Đã ký điện tử: {stamp.SignerName} · {signedAt}")
            .SetFont(font)
            .SetFontSize(6.5f)
            .SetFontColor(TextMuted)
            .SetTextAlignment(TextAlignment.CENTER)
            .SetMargin(0)
            .SetFixedLeading(captionHeight));

        Div content = new Div().SetMargin(0).SetPadding(0).Add(frame);
        if (showName && !string.IsNullOrWhiteSpace(stamp.SignerName))
        {
            content.Add(new Paragraph(stamp.SignerName.Trim())
                .SetFont(font)
                .SetFontSize(10f)
                .SetFontColor(TextDark)
                .SimulateBold()
                .SetTextAlignment(TextAlignment.CENTER)
                .SetMargin(0)
                .SetMarginTop(2f)
                .SetFixedLeading(12f));
        }

        SignatureFieldAppearance appearance = new(fieldName);
        appearance.SetContent(content);
        appearance.SetFont(font);
        // Trường biểu mẫu mặc định có khoảng đệm, làm dòng họ tên dưới khung bị đẩy ra ngoài và cắt mất.
        foreach (int side in new[] { Property.PADDING_TOP, Property.PADDING_RIGHT, Property.PADDING_BOTTOM, Property.PADDING_LEFT })
        {
            appearance.SetProperty(side, UnitValue.CreatePointValue(0));
        }
        return appearance;
    }

}
