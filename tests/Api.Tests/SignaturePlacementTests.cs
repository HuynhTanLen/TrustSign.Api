using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas.Parser;
using iText.Kernel.Pdf.Canvas.Parser.Data;
using iText.Kernel.Pdf.Canvas.Parser.Listener;
using TrustSign.Application.Modules.Contracts;

namespace TrustSign.Api.Tests;

/// <summary>Chữ ký trên PDF do hệ thống dựng phải nằm ngay dưới tiêu đề khu vực ký, bất kể tọa độ giao diện gửi lên.</summary>
public sealed class SignaturePlacementTests
{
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

    private static List<TextAt> AllText(byte[] pdfBytes)
    {
        using PdfDocument pdf = new(new PdfReader(new MemoryStream(pdfBytes)));
        List<TextAt> found = [];
        for (int p = 1; p <= pdf.GetNumberOfPages(); p++)
        {
            new PdfCanvasProcessor(new Collector(p, found)).ProcessPageContent(pdf.GetPage(p));
        }

        return found;
    }

    [Theory]
    [InlineData(2)]
    [InlineData(25)]
    [InlineData(38)]
    [InlineData(44)]
    [InlineData(47)]
    [InlineData(52)]
    [InlineData(70)]
    public void Stamps_sit_below_the_signature_header_on_the_same_page_for_any_content_length(int lines)
    {
        ContractPdfGenerator generator = new();
        string content = string.Join("\n", Enumerable.Range(1, lines).Select(i => $"Dòng nội dung số {i} của hợp đồng thử."));
        byte[] original = generator.RenderTemplateToPdf("Hợp đồng thử", "HD-PL", content, Now);

        // Tọa độ giao diện cố tình sai (giữa trang) để chứng minh PDF tự quyết vị trí.
        SignatureStamp[] stamps =
        [
            new(1, 80, 600, 175, 55, "Ký Một", Now, Png),
            new(1, 80, 600, 175, 55, "Ký Hai", Now, Png),
            new(1, 80, 600, 175, 55, "Ký Ba", Now, Png),
        ];
        byte[] signed = generator.ApplySignatures(original, stamps);

        List<TextAt> text = AllText(signed);
        TextAt header = text.Last(t => t.Text.Contains("XÁC NHẬN CHỮ KÝ", StringComparison.Ordinal));
        Assert.Contains(text, t => t.Page == header.Page && t.Text.Contains("ĐẠI DIỆN BÊN A", StringComparison.Ordinal));
        Assert.Contains(text, t => t.Page == header.Page && t.Text.Contains("ĐẠI DIỆN BÊN B", StringComparison.Ordinal));
        foreach (string name in new[] { "Ký Một", "Ký Hai", "Ký Ba" })
        {
            TextAt caption = text.Single(t => t.Text.Contains($"Đã ký điện tử: {name}", StringComparison.Ordinal));
            TextAt fullNameBelow = text.Single(t => t.Text == name);
            Assert.Equal(header.Page, caption.Page);
            Assert.True(caption.Y < header.Y, $"{name}: chú thích ở {caption.Y} phải thấp hơn tiêu đề ở {header.Y}");
            Assert.True(fullNameBelow.Y < caption.Y, $"{name}: họ tên đầy đủ ở {fullNameBelow.Y} phải nằm dưới khung ký ở {caption.Y}");
            Assert.True(caption.Y >= 20, $"{name}: chú thích ở {caption.Y} không được tràn khỏi đáy trang");
        }

        // Số trang không đổi so với bản gốc: chỉ vẽ thêm lên trang chứa tiêu đề.
        using PdfDocument a = new(new PdfReader(new MemoryStream(original)));
        using PdfDocument b = new(new PdfReader(new MemoryStream(signed)));
        Assert.Equal(a.GetNumberOfPages(), b.GetNumberOfPages());
    }

    [Fact]
    public void Uploaded_pdf_without_the_header_keeps_the_coordinates_the_user_placed()
    {
        // PDF tải lên không có tiêu đề của hệ thống nên không có gì để bám: dùng đúng tọa độ người dùng đặt (gốc dưới trái).
        using MemoryStream plain = new();
        using (PdfDocument doc = new(new PdfWriter(plain)))
        {
            doc.AddNewPage(iText.Kernel.Geom.PageSize.A4);
        }

        byte[] signed = new ContractPdfGenerator().ApplySignatures(
            plain.ToArray(), [new SignatureStamp(1, 100, 200, 175, 55, "Ký Tải Lên", Now, Png)]);

        TextAt caption = AllText(signed).Single(t => t.Text.Contains("Ký Tải Lên", StringComparison.Ordinal));
        Assert.InRange(caption.Y, 200, 215);
    }
}
