using System.Text.RegularExpressions;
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

            // Nội dung hợp đồng từ mẫu đã điền biến
            string normalized = renderedContent.Replace("\r\n", "\n").Replace('\r', '\n');
            // Dòng "[KHUNG] …" chỉ để giao diện mở lại khung tự dựng, không in.
            string[] lines = [.. normalized.Split('\n').Where(l => !l.StartsWith("[KHUNG]", StringComparison.Ordinal))];

            // Mẫu có bìa thì tên và số hợp đồng nằm trên trang bìa riêng; mẫu ngắn in ngay đầu trang.
            int coverStart = Array.IndexOf(lines, CoverStart);
            int coverEnd = Array.IndexOf(lines, CoverEnd);
            if (coverStart >= 0 && coverEnd > coverStart)
            {
                AddCover(doc, lines[(coverStart + 1)..coverEnd], contractCode, now);
                lines = [.. lines[(coverEnd + 1)..].SkipWhile(string.IsNullOrWhiteSpace)];
            }
            else
            {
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
            }

            Consortium? consortium = ReadConsortium(lines);
            lines = [.. lines.Where(l => !IsConsortiumMarker(l))];

            // Đậm, nghiêng có thể kéo qua nhiều dòng (giá trị điền nhiều dòng) nên giữ trạng thái giữa các dòng.
            bool bold = false;
            bool italic = false;
            foreach (string raw in lines)
            {
                (TextAlignment? align, string line) = ReadAlignment(raw);
                string plain = line.Replace(BoldMark.ToString(), "").Replace(ItalicMark.ToString(), "");
                string trimmedLine = plain.Trim();
                if (trimmedLine.Equals("CỘNG HÒA XÃ HỘI CHỦ NGHĨA VIỆT NAM", StringComparison.OrdinalIgnoreCase) ||
                    trimmedLine.Equals("Độc lập - Tự do - Hạnh phúc", StringComparison.OrdinalIgnoreCase) ||
                    trimmedLine.Equals(title.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (string.IsNullOrWhiteSpace(plain))
                {
                    doc.Add(new Paragraph(" ").SetFontSize(6));
                    continue;
                }

                Paragraph p = new Paragraph();
                AddRuns(p, line.TrimEnd(), ref bold, ref italic);
                p.SetFontSize(11)
                    .SetFontColor(TextDark)
                    .SetMultipliedLeading(1.35f)
                    .SetMarginBottom(6);

                bool isPart = trimmedLine.StartsWith("PHẦN ", StringComparison.Ordinal);
                if (isPart)
                {
                    p.SetTextAlignment(TextAlignment.CENTER).SetFontSize(12).SetMarginTop(8).SetKeepWithNext(true);
                }
                else if (SubItem.IsMatch(trimmedLine))
                {
                    p.SetMarginLeft(18);
                }

                if (isPart ||
                    PartyHeading.IsMatch(trimmedLine) ||
                    trimmedLine.StartsWith("ĐIỀU ", StringComparison.OrdinalIgnoreCase) ||
                    trimmedLine.StartsWith("I.", StringComparison.OrdinalIgnoreCase) ||
                    trimmedLine.StartsWith("II.", StringComparison.OrdinalIgnoreCase) ||
                    trimmedLine.StartsWith("III.", StringComparison.OrdinalIgnoreCase))
                {
                    p.SimulateBold();
                }

                if (align is { } chosen)
                {
                    p.SetTextAlignment(chosen);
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

            if (consortium is null)
            {
                Table partyTable = new Table(UnitValue.CreatePercentArray([1f, 1f]))
                    .UseAllAvailableWidth()
                    .SetMarginBottom(0);

                partyTable.AddCell(CreatePartyHeaderCell("ĐẠI DIỆN BÊN A"));
                partyTable.AddCell(CreatePartyHeaderCell("ĐẠI DIỆN BÊN B"));
                signatureSection.Add(partyTable);

                signatureSection.Add(new Div().SetHeight(SignatureZoneHeight));
            }
            else
            {
                AddConsortiumCells(signatureSection, consortium);
            }

            doc.Add(signatureSection);
        }

        return output.ToArray();
    }

    // Các dấu đánh trang bìa do giao diện ghi vào nội dung mẫu (contract-format.ts).
    private const string CoverStart = "[BÌA]";
    private const string CoverEnd = "[HẾT BÌA]";
    private const string CoverDate = "[NGÀY] ";
    private const string CoverNumber = "[SỐ]";

    /// <summary>Mục con ba cấp số trở lên (VD "9.1.1.") được thụt lề.</summary>
    private static readonly Regex SubItem = new(@"^(\d+\.){3,}\s", RegexOptions.Compiled);

    /// <summary>Tiêu đề hai bên ở Phần 1: "1. BÊN GIAO THẦU" (chữ in hoa).</summary>
    private static readonly Regex PartyHeading = new(@"^[12]\.\s+[^\p{Ll}]+$", RegexOptions.Compiled);

    /// <summary>Trang bìa: địa danh và ngày lập, tên hợp đồng, số, gói thầu, các bên; sau đó sang trang mới.</summary>
    private static void AddCover(Document doc, string[] lines, string contractCode, DateTimeOffset now)
    {
        DateTimeOffset local = now.ToOffset(VietnamOffset);
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].Trim();
            if (line.Length == 0)
            {
                continue;
            }

            Paragraph p;
            if (line.StartsWith(CoverDate, StringComparison.Ordinal))
            {
                p = new Paragraph($"{line[CoverDate.Length..]}, ngày {local.Day} tháng {local.Month} năm {local.Year}")
                    .SetTextAlignment(TextAlignment.RIGHT)
                    .SetFontSize(11)
                    .SetMarginBottom(90);
            }
            else if (line == CoverNumber)
            {
                p = new Paragraph($"Số: {contractCode}").SetFontSize(11).SetFontColor(TextMuted).SetMarginBottom(36);
            }
            else if (i + 1 < lines.Length && lines[i + 1].Trim() == CoverNumber)
            {
                p = new Paragraph(line).SetFontSize(18).SetFontColor(PrimaryBlue).SimulateBold();
            }
            else
            {
                p = new Paragraph(line).SetFontSize(12.5f).SetFontColor(TextDark).SimulateBold()
                    .SetMarginTop(line is "GIỮA" or "VÀ" ? 20 : 4);
            }

            if (!line.StartsWith(CoverDate, StringComparison.Ordinal))
            {
                p.SetTextAlignment(TextAlignment.CENTER);
            }

            doc.Add(p);
        }

        doc.Add(new AreaBreak(AreaBreakType.NEXT_PAGE));
    }

    // Ký tự đánh dấu định dạng của khung tự dựng (contract-style.ts), thuộc vùng dùng riêng của Unicode.
    private const char BoldMark = '\uE000';
    private const char ItalicMark = '\uE001';
    private const char AlignMark = '\uE002';

    /// <summary>Dòng bắt đầu bằng dấu căn lề kèm mã L, C, R hoặc J.</summary>
    private static (TextAlignment? Align, string Line) ReadAlignment(string line)
    {
        if (line.Length < 2 || line[0] != AlignMark)
        {
            return (null, line);
        }

        TextAlignment align = line[1] switch
        {
            'C' => TextAlignment.CENTER,
            'R' => TextAlignment.RIGHT,
            'J' => TextAlignment.JUSTIFIED,
            _ => TextAlignment.LEFT
        };
        return (align, line[2..]);
    }

    /// <summary>Ghi một dòng thành các đoạn chữ, mỗi dấu đậm hoặc nghiêng bật hoặc tắt kiểu tương ứng.</summary>
    private static void AddRuns(Paragraph paragraph, string line, ref bool bold, ref bool italic)
    {
        int start = 0;
        for (int i = 0; i <= line.Length; i++)
        {
            if (i < line.Length && line[i] != BoldMark && line[i] != ItalicMark)
            {
                continue;
            }

            if (i > start)
            {
                Text run = new(line[start..i]);
                if (bold)
                {
                    run.SimulateBold();
                }

                if (italic)
                {
                    run.SimulateItalic();
                }

                paragraph.Add(run);
            }

            if (i < line.Length)
            {
                if (line[i] == BoldMark)
                {
                    bold = !bold;
                }
                else
                {
                    italic = !italic;
                }
            }

            start = i + 1;
        }
    }

    // Hợp đồng có bên B liên danh: giao diện ghi cách ký, tên liên danh và các thành viên bằng các dòng đánh dấu.
    private const string SignEach = "[CHỮ KÝ] RIÊNG";
    private const string SignJoint = "[CHỮ KÝ] CHUNG";
    private const string ConsortiumName = "[LIÊN DANH] ";
    private const string ConsortiumMember = "[THÀNH VIÊN] ";

    private sealed record Consortium(string Name, IReadOnlyList<string> Members, bool Joint);

    private static bool IsConsortiumMarker(string line) =>
        line is SignEach or SignJoint ||
        line.StartsWith(ConsortiumName, StringComparison.Ordinal) ||
        line.StartsWith(ConsortiumMember, StringComparison.Ordinal);

    private static Consortium? ReadConsortium(string[] lines)
    {
        List<string> members = [.. lines
            .Where(l => l.StartsWith(ConsortiumMember, StringComparison.Ordinal))
            .Select(l => l[ConsortiumMember.Length..].Trim())];
        string? name = lines.FirstOrDefault(l => l.StartsWith(ConsortiumName, StringComparison.Ordinal));

        return name is null || members.Count == 0
            ? null
            : new Consortium(name[ConsortiumName.Length..].Trim(), members, lines.Contains(SignJoint));
    }

    /// <summary>
    /// Ký chung: Bên A và một ô cho cả liên danh. Ký riêng: Bên A một hàng, rồi mỗi thành viên một ô, hai ô một hàng.
    /// Thứ tự ô (trái sang phải, trên xuống dưới) trùng thứ tự người ký.
    /// </summary>
    private static void AddConsortiumCells(Div section, Consortium consortium)
    {
        string consortiumTitle = $"ĐẠI DIỆN BÊN B - LIÊN DANH {consortium.Name}";
        if (consortium.Joint)
        {
            Table row = new Table(UnitValue.CreatePercentArray([1f, 1f])).UseAllAvailableWidth();
            row.AddCell(CreateSignatureCell("ĐẠI DIỆN BÊN A", null));
            row.AddCell(CreateSignatureCell(
                consortiumTitle,
                $"Thành viên đứng đầu ký thay liên danh gồm: {string.Join("; ", consortium.Members)}"));
            section.Add(row);
            return;
        }

        Table partyA = new Table(UnitValue.CreatePercentArray([1f])).UseAllAvailableWidth();
        partyA.AddCell(CreateSignatureCell("ĐẠI DIỆN BÊN A", null));
        section.Add(partyA);

        section.Add(new Paragraph(consortiumTitle)
            .SetTextAlignment(TextAlignment.CENTER)
            .SetFontSize(10.5f)
            .SetFontColor(TextDark)
            .SetMarginBottom(6)
            .SimulateBold());

        Table members = new Table(UnitValue.CreatePercentArray([1f, 1f])).UseAllAvailableWidth();
        for (int i = 0; i < consortium.Members.Count; i++)
        {
            members.AddCell(CreateSignatureCell(
                $"{i + 1}. {consortium.Members[i]}",
                i == 0 ? "(Thành viên đứng đầu liên danh)" : "(Thành viên liên danh)",
                // Giữ chỗ cho tên dài hai dòng để mốc ký trong cùng hàng thẳng nhau.
                titleHeight: 28f));
        }

        if (consortium.Members.Count % 2 == 1)
        {
            members.AddCell(new Cell().SetBorder(Border.NO_BORDER));
        }

        section.Add(members);
    }

    /// <summary>Một ô ký: tên bên, ghi chú, dòng "(Ký, ghi rõ họ tên)" làm mốc đặt chữ ký và khoảng trống bên dưới.</summary>
    private static Cell CreateSignatureCell(string title, string? note, float titleHeight = 0f)
    {
        Cell cell = new Cell()
            .SetBorder(Border.NO_BORDER)
            .SetTextAlignment(TextAlignment.CENTER)
            .SetPadding(0)
            .SetPaddingLeft(4)
            .SetPaddingRight(4);

        cell.Add(new Paragraph(title).SetFontSize(9.5f).SetFontColor(TextDark).SetMarginBottom(1).SetMinHeight(titleHeight).SimulateBold());
        if (note is not null)
        {
            cell.Add(new Paragraph(note).SetFontSize(8f).SetFontColor(TextMuted).SetMargin(0));
        }

        cell.Add(new Paragraph(SignHint).SetFontSize(8.5f).SetFontColor(TextMuted).SetMargin(0));
        cell.Add(new Div().SetHeight(SignatureCellSpace));
        return cell;
    }

    private const string SignHint = "(Ký, ghi rõ họ tên)";
    private const float SignatureCellSpace = 80f;
    private const float SignatureCellGap = 6f;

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
    private sealed record SignatureHeaderPosition(
        int Page, float BaselineY, bool HasPartyColumns, bool IsConsortium, IReadOnlyList<(float CenterX, float Y)> Cells);

    private sealed class HeaderFinder : IEventListener
    {
        public float? BaselineY { get; private set; }
        public bool HasPartyColumns { get; private set; }
        public bool IsConsortium { get; private set; }

        /// <summary>Mốc "(Ký, ghi rõ họ tên)" nằm dưới tiêu đề, theo thứ tự vẽ: từng hàng, trái sang phải.</summary>
        public List<(float CenterX, float Y)> Cells { get; } = [];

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
            else
            {
                HasPartyColumns |= text.Contains("ĐẠI DIỆN BÊN", StringComparison.Ordinal);
                if (BaselineY is null)
                {
                    return;
                }

                IsConsortium |= text.Contains("LIÊN DANH", StringComparison.Ordinal);
                if (text.Contains("Ký, ghi rõ", StringComparison.Ordinal))
                {
                    LineSegment baseline = info.GetBaseline();
                    Cells.Add((
                        (baseline.GetStartPoint().Get(0) + baseline.GetEndPoint().Get(0)) / 2f,
                        baseline.GetStartPoint().Get(1)));
                }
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
                return new SignatureHeaderPosition(page, y, finder.HasPartyColumns, finder.IsConsortium, finder.Cells);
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

    /// <summary>Ô của liên danh nằm ngay dưới mốc thứ <paramref name="slot"/>.</summary>
    private static (int Page, Rectangle Box) ConsortiumSlot(SignatureHeaderPosition header, int slot)
    {
        // Người ký nhiều hơn số ô thì ký không hiện hình, tránh đè lên chữ ký của công ty khác.
        if (slot >= header.Cells.Count)
        {
            return (header.Page, new Rectangle(0, 0, 0, 0));
        }

        (float centerX, float y) = header.Cells[slot];
        return (header.Page, new Rectangle(centerX - (SlotWidth / 2f), y - SignatureCellGap - SlotHeight, SlotWidth, SlotHeight));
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
                (pageNumber, box) = header.IsConsortium
                    ? ConsortiumSlot(header, request.Slot)
                    : SlotBelowHeader(header, request.Slot);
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
