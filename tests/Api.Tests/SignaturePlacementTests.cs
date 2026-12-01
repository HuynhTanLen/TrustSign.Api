using iText.Forms;
using iText.Forms.Fields;
using iText.Kernel.Geom;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas.Parser;
using iText.Kernel.Pdf.Canvas.Parser.Data;
using iText.Kernel.Pdf.Canvas.Parser.Listener;
using TrustSign.Application.Modules.Contracts;
using TrustSign.Application.Modules.Pki;

namespace TrustSign.Api.Tests;

/// <summary>Ô chữ ký trên PDF do hệ thống dựng phải nằm ngay dưới tiêu đề khu vực ký, bất kể tọa độ giao diện gửi lên.</summary>
public sealed class SignaturePlacementTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static readonly DateTimeOffset Now = new(2026, 11, 13, 4, 43, 0, TimeSpan.Zero);
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");

    private sealed record TextAt(int Page, float Y, string Text);

    private sealed class Collector(int page, List<TextAt> into) : IEventListener
    {
        public void EventOccurred(IEventData data, EventType type)
        {
            if (data is TextRenderInfo t)
            {
                into.Add(new TextAt(page, t.GetBaseline().GetStartPoint().Get(1), t.GetText()));
            }
        }

        public ICollection<EventType> GetSupportedEvents() => [EventType.RENDER_TEXT];
    }

    private static List<TextAt> PageText(byte[] pdfBytes)
    {
        using PdfDocument pdf = new(new PdfReader(new MemoryStream(pdfBytes)));
        List<TextAt> found = [];
        for (int p = 1; p <= pdf.GetNumberOfPages(); p++)
        {
            new PdfCanvasProcessor(new Collector(p, found)).ProcessPageContent(pdf.GetPage(p));
        }

        return found;
    }

    /// <summary>Trang và khung của trường chữ ký <paramref name="field"/>.</summary>
    private static (int Page, Rectangle Rect) FieldBox(byte[] pdfBytes, string field)
    {
        using PdfDocument pdf = new(new PdfReader(new MemoryStream(pdfBytes)));
        PdfFormField formField = PdfFormCreator.GetAcroForm(pdf, false).GetField(field);
        var widget = formField.GetWidgets()[0];
        return (pdf.GetPageNumber(widget.GetPage()), widget.GetRectangle().ToRectangle());
    }

    private static async Task<byte[]> SignAllAsync(ContractPdfGenerator generator, byte[] pdf, TestPki pki, params SignatureStamp[] stamps)
    {
        byte[] current = generator.PrepareForSigning(pdf);
        for (int i = 0; i < stamps.Length; i++)
        {
            SigningCredential credential = await pki.Certificates.IssueAsync(
                new SignerSubject(stamps[i].SignerName, $"ky{i}@test.vn", null, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()),
                Cancel);
            current = generator.SignPades(current, new PadesSignRequest(stamps[i], i, $"Signature{i + 1}", credential, "Thử"));
        }

        return current;
    }

    [Theory]
    [InlineData(2)]
    [InlineData(25)]
    [InlineData(38)]
    [InlineData(44)]
    [InlineData(47)]
    [InlineData(52)]
    [InlineData(70)]
    public async Task Signature_fields_sit_below_the_signature_header_on_the_same_page_for_any_content_length(int lines)
    {
        ContractPdfGenerator generator = new();
        string content = string.Join("\n", Enumerable.Range(1, lines).Select(i => $"Dòng nội dung số {i} của hợp đồng thử."));
        byte[] original = generator.RenderTemplateToPdf("Hợp đồng thử", "HD-PL", content, Now);

        // Tọa độ giao diện cố tình sai (giữa trang) để chứng minh PDF tự quyết vị trí.
        byte[] signed = await SignAllAsync(
            generator,
            original,
            new TestPki(TimeProvider.System),
            new SignatureStamp(1, 80, 600, 175, 55, "Ký Một", Now, Png),
            new SignatureStamp(1, 80, 600, 175, 55, "Ký Hai", Now, Png),
            new SignatureStamp(1, 80, 600, 175, 55, "Ký Ba", Now, Png));

        List<TextAt> text = PageText(signed);
        TextAt header = text.Last(t => t.Text.Contains("XÁC NHẬN CHỮ KÝ", StringComparison.Ordinal));
        Assert.Contains(text, t => t.Page == header.Page && t.Text.Contains("ĐẠI DIỆN BÊN A", StringComparison.Ordinal));
        Assert.Contains(text, t => t.Page == header.Page && t.Text.Contains("ĐẠI DIỆN BÊN B", StringComparison.Ordinal));

        foreach (string field in new[] { "Signature1", "Signature2", "Signature3" })
        {
            (int page, Rectangle rect) = FieldBox(signed, field);
            Assert.Equal(header.Page, page);
            Assert.True(rect.GetTop() < header.Y, $"{field}: khung ở {rect.GetTop()} phải thấp hơn tiêu đề ở {header.Y}");
            Assert.True(rect.GetBottom() >= 8, $"{field}: khung ở {rect.GetBottom()} không được tràn khỏi đáy trang");
        }

        // Ô 1 và 2 cùng hàng (cột A, cột B), ô 3 xuống hàng dưới.
        Assert.Equal(FieldBox(signed, "Signature1").Rect.GetBottom(), FieldBox(signed, "Signature2").Rect.GetBottom(), 1f);
        Assert.True(FieldBox(signed, "Signature3").Rect.GetTop() < FieldBox(signed, "Signature1").Rect.GetBottom());

        // Số trang không đổi so với bản gốc.
        using PdfDocument a = new(new PdfReader(new MemoryStream(original)));
        using PdfDocument b = new(new PdfReader(new MemoryStream(signed)));
        Assert.Equal(a.GetNumberOfPages(), b.GetNumberOfPages());
    }

    [Fact]
    public void Contract_cover_is_its_own_first_page_with_the_date_and_number_filled_in()
    {
        string content = string.Join("\n",
            "CỘNG HÒA XÃ HỘI CHỦ NGHĨA VIỆT NAM", "Độc lập - Tự do - Hạnh phúc", "",
            "[BÌA]", "[NGÀY] Cần Thơ", "HỢP ĐỒNG THỬ", "[SỐ]", "GIỮA", "CÔNG TY A", "VÀ", "CÔNG TY B", "[HẾT BÌA]", "",
            "PHẦN 1. THÔNG TIN GIAO DỊCH", "9.1. Khoản thử", "9.1.1. Mục con thử");

        byte[] pdf = new ContractPdfGenerator().RenderTemplateToPdf("Hợp đồng thử", "HD-BIA", content, Now);

        List<TextAt> text = PageText(pdf);
        string Page(int page) => string.Concat(text.Where(t => t.Page == page).Select(t => t.Text));

        Assert.Contains("Cần Thơ, ngày 13 tháng 11 năm 2026", Page(1));
        Assert.Contains("Số: HD-BIA", Page(1));
        Assert.Contains("CÔNG TY B", Page(1));
        Assert.DoesNotContain("PHẦN 1", Page(1));
        Assert.DoesNotContain("[", Page(1) + Page(2));
        Assert.Contains("PHẦN 1", Page(2));
        Assert.Contains("XÁC NHẬN CHỮ KÝ", Page(2));
    }

    [Fact]
    public void Self_built_skeleton_without_a_cover_prints_the_title_once_and_hides_its_stored_tree()
    {
        string content = string.Join("\n",
            "[KHUNG] {\"cover\":false,\"tree\":[]}", "CỘNG HÒA XÃ HỘI CHỦ NGHĨA VIỆT NAM", "Độc lập - Tự do - Hạnh phúc", "",
            "Đoạn văn không đánh số", "ĐIỀU 1. NỘI DUNG");

        List<TextAt> text = PageText(new ContractPdfGenerator().RenderTemplateToPdf("Hợp đồng khung", "HD-KH", content, Now));
        string all = string.Concat(text.Select(t => t.Text));

        Assert.DoesNotContain("KHUNG]", all);
        Assert.DoesNotContain("cover", all);
        Assert.Contains("HỢP ĐỒNG KHUNG", all);
        Assert.Contains("Đoạn văn không đánh số", all);
        Assert.Single(text, t => t.Text.Contains("CỘNG HÒA", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false, 6)]
    [InlineData(true, 2)]
    public async Task Consortium_signatures_each_get_their_own_cell_and_all_stay_valid(bool joint, int signers)
    {
        List<string> lines = ["ĐIỀU 1. NỘI DUNG"];
        lines.AddRange(Enumerable.Range(1, 12).Select(i => $"1.{i}. Khoản thử số {i}."));
        lines.Add(joint ? "[CHỮ KÝ] CHUNG" : "[CHỮ KÝ] RIÊNG");
        lines.Add("[LIÊN DANH] HƯNG THỊNH - NAM VIỆT");
        lines.AddRange(Enumerable.Range(1, 5).Select(i => $"[THÀNH VIÊN] CÔNG TY TRÁCH NHIỆM HỮU HẠN XÂY DỰNG VÀ THƯƠNG MẠI SỐ {i}"));

        ContractPdfGenerator generator = new();
        byte[] original = generator.RenderTemplateToPdf("Hợp đồng liên danh", "HD-LD", string.Join("\n", lines), Now);
        string[] names = [.. Enumerable.Range(1, signers).Select(i => $"Người Ký {i}")];
        byte[] signed = await SignAllAsync(
            generator,
            original,
            new TestPki(TimeProvider.System),
            [.. names.Select(n => new SignatureStamp(1, 80, 600, 175, 55, n, Now, Png))]);

        List<TextAt> text = PageText(signed);
        Assert.DoesNotContain("[", string.Concat(text.Select(t => t.Text)));
        TextAt header = text.Last(t => t.Text.Contains("XÁC NHẬN CHỮ KÝ", StringComparison.Ordinal));
        // Cả khối nằm trọn trên một trang với tiêu đề.
        Assert.Equal(signers, text.Count(t => t.Page == header.Page && t.Text.Contains("Ký, ghi rõ", StringComparison.Ordinal)));

        List<Rectangle> boxes = [];
        using PdfDocument pdf = new(new PdfReader(new MemoryStream(signed)));
        iText.Signatures.SignatureUtil util = new(pdf);
        for (int i = 1; i <= signers; i++)
        {
            (int page, Rectangle rect) = FieldBox(signed, $"Signature{i}");
            Assert.Equal(header.Page, page);
            Assert.True(rect.GetBottom() >= 20 && rect.GetTop() < header.Y, $"ô {i} nằm ngoài khối ký: {rect.GetBottom()}..{rect.GetTop()}");
            Assert.True(rect.GetWidth() > 100, $"ô {i} không hiện");
            Assert.DoesNotContain(boxes, other => other.Overlaps(rect));
            boxes.Add(rect);
            Assert.True(util.ReadSignatureData($"Signature{i}").VerifySignatureIntegrityAndAuthenticity(), $"chữ ký {i} hỏng");
        }

        // Ô đầu là Bên A ở trên hoặc bên trái; các thành viên xếp hai ô một hàng, trên xuống dưới.
        if (joint)
        {
            Assert.True(boxes[0].GetX() < boxes[1].GetX());
        }
        else
        {
            Assert.True(boxes[1].GetTop() < boxes[0].GetBottom());
            Assert.True(boxes[1].GetX() < boxes[2].GetX());
            Assert.Equal(boxes[1].GetY(), boxes[2].GetY(), 1f);
            Assert.True(boxes[3].GetTop() < boxes[1].GetBottom());
            Assert.True(boxes[5].GetTop() < boxes[3].GetBottom());
        }
    }

    private sealed record StyledText(string Text, float X, bool Bold, bool Italic);

    private sealed class StyleCollector(List<StyledText> into) : IEventListener
    {
        public void EventOccurred(IEventData data, EventType type)
        {
            if (data is TextRenderInfo t)
            {
                // Đậm giả lập vẽ cả nét viền (chế độ 2); nghiêng giả lập làm xiên ma trận chữ.
                into.Add(new StyledText(
                    t.GetText(),
                    t.GetBaseline().GetStartPoint().Get(0),
                    t.GetTextRenderMode() == 2,
                    Math.Abs(t.GetTextMatrix().Get(iText.Kernel.Geom.Matrix.I21)) > 0.01f));
            }
        }

        public ICollection<EventType> GetSupportedEvents() => [EventType.RENDER_TEXT];
    }

    [Fact]
    public void Skeleton_formatting_marks_become_alignment_bold_and_italic_and_never_print()
    {
        const char bold = '\uE000';
        const char italic = '\uE001';
        const char align = '\uE002';
        string content = string.Join("\n",
            $"{align}LTraiThu", $"{align}CGiuaThu", $"{align}RPhaiThu",
            $"Thuong {bold}DamThu{bold} {italic}NghiengThu{italic} ConLai 5*10*2",
            $"{align}CĐIỀU 1. GIỮA");

        byte[] pdf = new ContractPdfGenerator().RenderTemplateToPdf("Hợp đồng thử", "HD-DD", content, Now);

        List<StyledText> text = [];
        using PdfDocument doc = new(new PdfReader(new MemoryStream(pdf)));
        new PdfCanvasProcessor(new StyleCollector(text)).ProcessPageContent(doc.GetPage(1));
        StyledText Find(string word) => text.First(t => t.Text.Contains(word, StringComparison.Ordinal));

        Assert.DoesNotContain(text, t => t.Text.Any(c => c is bold or italic or align));
        Assert.True(Find("TraiThu").X < Find("GiuaThu").X && Find("GiuaThu").X < Find("PhaiThu").X);
        Assert.True(Find("ĐIỀU 1").X > Find("TraiThu").X + 100, "tiêu đề điều phải được căn giữa");
        Assert.True(Find("DamThu").Bold && !Find("DamThu").Italic);
        Assert.True(Find("NghiengThu").Italic && !Find("NghiengThu").Bold);
        Assert.False(Find("ConLai").Bold || Find("ConLai").Italic);
        Assert.Contains("5*10*2", Find("ConLai").Text + string.Concat(text.Select(t => t.Text)));
    }

    [Fact]
    public async Task Uploaded_pdf_without_the_header_keeps_the_coordinates_the_user_placed()
    {
        // PDF tải lên không có tiêu đề của hệ thống nên không có gì để bám: dùng đúng tọa độ người dùng đặt (gốc dưới trái).
        using MemoryStream plain = new();
        using (PdfDocument doc = new(new PdfWriter(plain)))
        {
            doc.AddNewPage(PageSize.A4);
        }

        byte[] signed = await SignAllAsync(
            new ContractPdfGenerator(),
            plain.ToArray(),
            new TestPki(TimeProvider.System),
            new SignatureStamp(1, 100, 200, 175, 55, "Ký Tải Lên", Now, Png));

        (_, Rectangle rect) = FieldBox(signed, "Signature1");
        Assert.Equal(100, rect.GetX(), 1f);
        Assert.Equal(200, rect.GetY(), 1f);
        Assert.Equal(175, rect.GetWidth(), 1f);
    }
}
