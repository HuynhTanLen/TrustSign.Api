using System.Text;
using TrustSign.Application.Modules.Contracts;
using TrustSign.Application.Modules.Pki;

namespace TrustSign.Api.Tests;

/// <summary>
/// SIG-02, TC03: ký PAdES-B-B nối tiếp qua CA nội bộ, đọc lại bằng bộ kiểm chữ ký của module Pki.
/// </summary>
public sealed class PadesSigningTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    // Giờ thật: chữ ký kiểm chuỗi chứng thư tại thời điểm ký, mà CA trong test được tạo theo đồng hồ hệ thống.
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");

    private readonly ContractPdfGenerator _generator = new();
    private readonly TestPki _pki = new(TimeProvider.System);

    private async Task<byte[]> SignAsync(byte[] pdf, int slot, string name, string email)
    {
        SigningCredential credential = await _pki.Certificates.IssueAsync(
            new SignerSubject(name, email, "Công ty A, chi nhánh 1", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()),
            Cancel);
        return _generator.SignPades(
            pdf,
            new PadesSignRequest(new SignatureStamp(1, 0, 0, 175, 55, name, Now, Png), slot, $"Signature{slot + 1}", credential, "Ký thử"));
    }

    private async Task<byte[]> TwoPartySignedAsync()
    {
        byte[] original = _generator.PrepareForSigning(
            _generator.RenderTemplateToPdf("Hợp đồng dịch vụ", "HD-T1", "Điều 2. Giá trị hợp đồng: 10.000.000 VND.", Now));
        byte[] afterA = await SignAsync(original, 0, "Huỳnh Tấn Huy", "huy@test.vn");
        return await SignAsync(afterA, 1, "Huỳnh Tấn Lên", "len@test.vn");
    }

    [Fact]
    public async Task Two_sequential_signatures_are_both_valid_and_chain_to_the_internal_root()
    {
        byte[] signed = await TwoPartySignedAsync();

        IReadOnlyList<PdfSignatureInfo> signatures = await _pki.Verifier.InspectAsync(signed, Cancel);

        Assert.Equal(["Signature1", "Signature2"], signatures.Select(s => s.FieldName));
        Assert.All(signatures, s => Assert.True(s.Valid, $"{s.FieldName}: integrity={s.IntegrityValid} chain={s.TrustedChain}"));
        Assert.Equal("Huỳnh Tấn Huy", signatures[0].SignerName);
        Assert.Equal("huy@test.vn", signatures[0].SignerEmail);
        Assert.Equal("Chu Tin Issuing CA 1", signatures[0].Issuer);
        // Chữ ký A chỉ phủ revision 1; chữ ký B (nối sau) phủ cả file.
        Assert.False(signatures[0].CoversWholeDocument);
        Assert.True(signatures[1].CoversWholeDocument);
        Assert.Equal(2, _pki.Repository.Issued.Count);
        Assert.Equal(signatures.Select(s => s.SerialNumber).Order(), _pki.Repository.Issued.Select(c => c.SerialNumber).Order());

        // Xuất file để mở thử bằng Adobe Reader (cài chứng thư gốc đi kèm thì chữ ký báo hợp lệ).
        if (RepoRoot() is { } root)
        {
            string dir = Path.Combine(root, "artifacts", "pades");
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, "hop-dong-2-chu-ky.pdf"), signed);
            File.WriteAllBytes(Path.Combine(dir, "chu-tin-root-ca.cer"), await _pki.Service.GetRootCertificateAsync(Cancel));
        }
    }

    private static string? RepoRoot()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "TrustSign.slnx")))
            {
                return dir.FullName;
            }
        }

        return null;
    }

    [Fact]
    public async Task Changing_the_contract_amount_after_signing_breaks_the_signatures_TC03()
    {
        byte[] signed = await TwoPartySignedAsync();

        // Sửa chữ số đầu của "10.000.000" trong luồng nội dung đã nén thì không dò được; sửa một byte bất kỳ trong
        // vùng đầu file (thuộc phạm vi ByteRange của cả hai chữ ký) là đủ để mô phỏng việc sửa nội dung.
        byte[] tampered = (byte[])signed.Clone();
        int index = Encoding.ASCII.GetString(tampered).IndexOf("/Producer", StringComparison.Ordinal);
        Assert.True(index > 0);
        tampered[index + 3] ^= 0x01;

        IReadOnlyList<PdfSignatureInfo> signatures = await _pki.Verifier.InspectAsync(tampered, Cancel);

        Assert.NotEmpty(signatures);
        Assert.All(signatures, s => Assert.False(s.IntegrityValid, $"{s.FieldName} phải báo đã bị sửa"));
    }

    [Theory]
    [InlineData("info", false)]
    [InlineData("note", true)]
    [InlineData("draw", true)]
    public async Task Saving_after_signing_only_counts_as_a_change_when_a_page_looks_different(string edit, bool pagesChanged)
    {
        byte[] signed = await TwoPartySignedAsync();
        using MemoryStream output = new();
        using (iText.Kernel.Pdf.PdfDocument doc = new(
                   new iText.Kernel.Pdf.PdfReader(new MemoryStream(signed)),
                   new iText.Kernel.Pdf.PdfWriter(output),
                   new iText.Kernel.Pdf.StampingProperties().UseAppendMode()))
        {
            iText.Kernel.Pdf.PdfPage page = doc.GetPage(1);
            if (edit == "info")
            {
                // Giống Foxit lưu sau khi highlight rồi xóa: ghi lại trang và thông tin file, không đổi gì nhìn thấy.
                doc.GetDocumentInfo().SetSubject("Lưu lại sau khi ký");
                page.SetModified();
            }
            else if (edit == "note")
            {
                iText.Kernel.Pdf.Annot.PdfTextAnnotation note = new(new iText.Kernel.Geom.Rectangle(100, 600, 20, 20));
                note.SetContents("Ghi chú thêm");
                page.AddAnnotation(note);
            }
            else
            {
                new iText.Kernel.Pdf.Canvas.PdfCanvas(page).Rectangle(100, 600, 200, 20).Fill();
            }
        }

        PdfSignatureInfo last = (await _pki.Verifier.InspectAsync(output.ToArray(), Cancel))[^1];

        Assert.True(last.IntegrityValid);
        Assert.False(last.CoversWholeDocument);
        Assert.Equal(pagesChanged, last.PagesChangedAfter);
    }

    [Fact]
    public async Task Revoked_certificate_makes_the_signature_invalid()
    {
        byte[] signed = await TwoPartySignedAsync();
        string serialA = (await _pki.Verifier.InspectAsync(signed, Cancel))[0].SerialNumber;

        Assert.True((await _pki.Service.RevokeAsync(Guid.NewGuid(), serialA, "Phát hiện mạo danh", Cancel)).IsSuccess);

        IReadOnlyList<PdfSignatureInfo> after = await _pki.Verifier.InspectAsync(signed, Cancel);
        Assert.True(after[0].Revoked);
        Assert.False(after[0].Valid);
        Assert.True(after[1].Valid);
    }

    [Fact]
    public async Task Signature_from_another_ca_is_not_trusted()
    {
        byte[] original = _generator.PrepareForSigning(_generator.RenderTemplateToPdf("HĐ", "HD-T2", "Nội dung.", Now));
        TestPki rogue = new(TimeProvider.System);
        SigningCredential credential = await rogue.Certificates.IssueAsync(
            new SignerSubject("Kẻ Giả", "gia@test.vn", null, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()), Cancel);
        byte[] signed = _generator.SignPades(
            original,
            new PadesSignRequest(new SignatureStamp(1, 0, 0, 175, 55, "Kẻ Giả", Now, Png), 0, "Signature1", credential, "Giả"));

        PdfSignatureInfo signature = Assert.Single(await _pki.Verifier.InspectAsync(signed, Cancel));
        Assert.True(signature.IntegrityValid);
        Assert.False(signature.TrustedChain);
        Assert.False(signature.Valid);
    }
}
