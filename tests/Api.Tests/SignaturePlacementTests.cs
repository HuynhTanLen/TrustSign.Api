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
