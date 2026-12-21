using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TrustSign.Application.Modules.Contracts;
using TrustSign.Application.Modules.Media;
using TrustSign.Application.Modules.Notifications;
using TrustSign.Application.Modules.Subscriptions;
using TrustSign.Common;
using TrustSign.Common.Enums;
using TrustSign.Common.Errors;
using TrustSign.Domain.Entities.Audit;
using TrustSign.Domain.Entities.Contracts;
using TrustSign.Domain.Entities.Identity;
using TrustSign.Domain.IRepositories;
using TrustSign.Domain.IRepositories.Contracts;
using TrustSign.Domain.IRepositories.Identity;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Canvas.Parser;

namespace TrustSign.Api.Tests;

public sealed class ContractFlowTests : IDisposable
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private readonly string _tempStorageDir = Path.Combine(
        Path.GetTempPath(),
        "trustsign-contract-tests-" + Guid.NewGuid().ToString("N"));

    private readonly FakeClock _clock = new(new DateTimeOffset(2026, 10, 31, 9, 0, 0, TimeSpan.Zero));
    private readonly InMemoryContractStore _store = new();
    private readonly ConfigurableQuotaService _quota = new();
    private readonly RecordingEmailSender _emails = new();
    private readonly ToggleIdentityChecker _identity = new();
    private readonly ToggleTenantChecker _tenantVerified = new();
    private readonly FakeMembers _members = new();
    private readonly InMemoryAuditLogger _audit;
    private readonly TestPki _pki;

    // Đủ để qua kiểm tra chữ ký PNG: 8 byte đầu là magic bytes của PNG.
    // PNG 1x1 thật: server đóng chữ ký lên PDF nên chỉ đúng vài byte đầu là chưa đủ.
    private const string RealPngBase64 =
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==";

    private static readonly string TestSignaturePng = "data:image/png;base64," + RealPngBase64;
    private readonly IMediaStorage _fileStorage;
    private readonly IContractPdfGenerator _pdfGenerator = new ContractPdfGenerator();
    private readonly ITemplateService _templateService;
    private readonly IContractService _contractService;

    private readonly Guid _tenantA = Guid.NewGuid();
    private readonly Guid _tenantB = Guid.NewGuid();
    private readonly Guid _ownerUserId = Guid.NewGuid();

    public ContractFlowTests()
    {
        IOptions<MediaOptions> storageOptions = Options.Create(new MediaOptions
        {
            StorageRootPath = _tempStorageDir,
            PublicApiBaseUrl = "http://localhost:5050",
            TokenSecret = "test_hmac_secret_key_for_document_tokens_2026",
            UrlLifetimeMinutes = 30
        });

        IOptions<SmtpOptions> smtpOptions = Options.Create(new SmtpOptions
        {
            FrontendBaseUrl = "http://localhost:3000"
        });

        _fileStorage = new LocalMediaStorage(storageOptions);
        _audit = new InMemoryAuditLogger(_clock);
        _pki = new TestPki(_clock);
        _templateService = new TemplateService(_store, _store, _clock);
        _contractService = new ContractService(
            _store,
            _store,
            _store,
            _members,
            _identity,
            _tenantVerified,
            _fileStorage,
            new HmacMediaSigner(storageOptions),
            _pdfGenerator,
            _quota,
            _store,
            _emails,
            _audit,
            smtpOptions,
            _pki.Certificates,
            _pki.Verifier,
            _clock,
            NullLogger<ContractService>.Instance);

        _store.SeedUser(_ownerUserId, "Nguyễn Văn Chủ DN", "owner@chutin.vn");
    }

    /// <summary>Khai báo người ký của doanh nghiệp A: người đại diện và (tùy chọn) người được ủy quyền.</summary>
    private void UseCompanySigner(string? representativeEmail, string? signatoryEmail = null) =>
        _members.Tenants[_tenantA] = Tenant.Create(
            "Công ty A", "0101234567", null, null, _ownerUserId, _clock.GetUtcNow(),
            "Giám Đốc A", "Giám đốc", null, representativeEmail,
            signatoryEmail is null ? null : new Tenant.Signatory("Người Ủy Quyền", "Phó giám đốc", signatoryEmail, "Giấy ủy quyền 01/2026"));

    [Fact]
    public async Task Company_signs_only_through_its_representative_or_authorized_signatory()
    {
        DateTimeOffset dueAt = _clock.GetUtcNow().AddDays(7);
        byte[] pdf = _pdfGenerator.RenderTemplateToPdf("HĐ", "HD-01", "Nội dung", _clock.GetUtcNow());
        SetSignerItemDto partner = new("Đối tác B", "b@b.vn", 2);

        // Doanh nghiệp chưa khai email người ký: không gửi được, báo rõ cần khai trong cài đặt.
        UseCompanySigner(null);
        Guid id = (await _contractService.UploadDraftAsync(
            _tenantA, _ownerUserId, "HĐ thiếu người ký", pdf, [new("Đại diện A", "gd@a.vn", 1), partner], Cancel)).Value.ContractId;
        Result notConfigured = await _contractService.SendForSigningAsync(
            _tenantA, _ownerUserId, TenantRole.TenantOwner, id, new SendContractRequestDto(dueAt), Cancel);
        Assert.Equal(ContractErrors.CompanySignerNotConfigured.Code, notConfigured.Error.Code);

        // Người giữ tài khoản tự đặt mình làm người ký Bên A: bị chặn vì họ không phải người có thẩm quyền ký.
        UseCompanySigner("gd@a.vn", "uq@a.vn");
        Guid selfSigned = (await _contractService.UploadDraftAsync(
            _tenantA, _ownerUserId, "HĐ người quản lý tự ký", pdf, [new("Người Quản Lý", "owner@chutin.vn", 1), partner], Cancel)).Value.ContractId;
        Result selfSend = await _contractService.SendForSigningAsync(
            _tenantA, _ownerUserId, TenantRole.TenantOwner, selfSigned, new SendContractRequestDto(dueAt), Cancel);
        Assert.Equal(ContractErrors.CompanySignerRequired.Code, selfSend.Error.Code);

        // Người đại diện chỉ đứng vai người duyệt (không có ô ký) thì doanh nghiệp vẫn chưa ký.
        Result onlyApproves = await _contractService.SetSignersAsync(
            _tenantA, _ownerUserId, TenantRole.TenantOwner, id,
            new SetSignersRequestDto([new("Giám Đốc A", "gd@a.vn", 1, Role: RecipientRole.Approver), partner]), Cancel);
        Assert.True(onlyApproves.IsSuccess);
        Result refused = await _contractService.SendForSigningAsync(
            _tenantA, _ownerUserId, TenantRole.TenantOwner, id, new SendContractRequestDto(dueAt), Cancel);
        Assert.Equal(ContractErrors.CompanySignerRequired.Code, refused.Error.Code);
        Assert.Equal(0, _quota.ConsumedCount);

        // Người được ủy quyền ký (email khác hoa thường vẫn khớp): gửi được.
        await _contractService.SetSignersAsync(
            _tenantA, _ownerUserId, TenantRole.TenantOwner, id,
            new SetSignersRequestDto([new("Người Ủy Quyền", "UQ@a.vn", 1), partner]), Cancel);
        Result sent = await _contractService.SendForSigningAsync(
            _tenantA, _ownerUserId, TenantRole.TenantOwner, id, new SendContractRequestDto(dueAt), Cancel);
        Assert.True(sent.IsSuccess);
    }

    [Fact]
    public async Task Contracts_at_or_above_the_approval_threshold_need_the_rule_approvers_before_the_company_signer()
    {
        DateTimeOffset dueAt = _clock.GetUtcNow().AddDays(7);
        byte[] pdf = _pdfGenerator.RenderTemplateToPdf("HĐ", "HD-DUYET", "Nội dung", _clock.GetUtcNow());
        UseCompanySigner("gd@a.vn");
        Assert.True(_members.Tenants[_tenantA].SetApprovalRule(100_000_000,
        [
            new Tenant.Approver("Trưởng Phòng KD", "Trưởng phòng kinh doanh", "kd@a.vn"),
            new Tenant.Approver("Pháp Chế", "Trưởng phòng pháp chế", "pc@a.vn"),
        ]).IsSuccess);

        SetSignerItemDto director = new("Giám Đốc A", "gd@a.vn", 3);
        SetSignerItemDto partner = new("Đối tác B", "b@b.vn", 4);
        SetSignerItemDto sales = new("Trưởng Phòng KD", "KD@a.vn", 1, Role: RecipientRole.Approver);
        SetSignerItemDto legal = new("Pháp Chế", "pc@a.vn", 2, Role: RecipientRole.Approver);

        async Task<Result> SendAsync(long? value, params SetSignerItemDto[] recipients)
        {
            Guid id = (await _contractService.UploadDraftAsync(_tenantA, _ownerUserId, "HĐ có ngưỡng", pdf, recipients, Cancel)).Value.ContractId;
            return await _contractService.SendForSigningAsync(
                _tenantA, _ownerUserId, TenantRole.TenantOwner, id, new SendContractRequestDto(dueAt, value), Cancel);
        }

        // Có quy tắc duyệt thì phải khai giá trị hợp đồng; giá trị âm không hợp lệ.
        Assert.Equal(ContractErrors.ContractValueRequired.Code, (await SendAsync(null, director with { Order = 1 }, partner)).Error.Code);
        Assert.Equal(ContractErrors.InvalidContractValue.Code, (await SendAsync(-1, director with { Order = 1 }, partner)).Error.Code);

        // Dưới ngưỡng: người giữ tài khoản gửi thẳng cho giám đốc ký.
        Assert.True((await SendAsync(99_999_999, director with { Order = 1 }, partner)).IsSuccess);

        // Từ ngưỡng trở lên: thiếu một người duyệt, hoặc người duyệt đứng sau giám đốc, đều bị chặn.
        Assert.Equal(ContractErrors.RequiredApproversMissing.Code, (await SendAsync(100_000_000, sales, director, partner)).Error.Code);
        Assert.Equal(ContractErrors.RequiredApproversMissing.Code,
            (await SendAsync(100_000_000, director with { Order = 1 }, sales with { Order = 2 }, legal with { Order = 3 }, partner)).Error.Code);
        // Có mặt nhưng chỉ là người nhận bản sao thì chưa phải đã duyệt.
        Assert.Equal(ContractErrors.RequiredApproversMissing.Code,
            (await SendAsync(100_000_000, sales, legal with { Role = RecipientRole.Cc }, director, partner)).Error.Code);

        // Đủ người duyệt, đứng trước giám đốc: gửi được, giá trị được lưu cùng hợp đồng.
        Guid okId = (await _contractService.UploadDraftAsync(_tenantA, _ownerUserId, "HĐ lớn", pdf, [sales, legal, director, partner], Cancel)).Value.ContractId;
        Result sent = await _contractService.SendForSigningAsync(
            _tenantA, _ownerUserId, TenantRole.TenantOwner, okId, new SendContractRequestDto(dueAt, 250_000_000), Cancel);
        Assert.True(sent.IsSuccess);
        ContractDetailDto detail = (await _contractService.GetByIdAsync(_tenantA, _ownerUserId, TenantRole.TenantOwner, okId, Cancel)).Value;
        Assert.Equal(250_000_000, detail.ContractValue);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempStorageDir))
            {
                Directory.Delete(_tempStorageDir, recursive: true);
            }
        }
        catch
        {
            // ignore cleanup errors
        }
    }

    [Fact]
    public async Task Template_crud_extracts_variables_in_order_of_appearance_CON03()
    {
        Result<TemplateSummaryDto> created = await _templateService.CreateAsync(
            _tenantA,
            _ownerUserId,
            new SaveTemplateRequestDto(
                "Hợp đồng dịch vụ phần mềm",
                "Bên A: {{ten_ben_a}} ký với Bên B: {{ten_ben_b}} (MST: {{ma_so_thue}}). Đại diện {{ten_ben_a}} xác nhận giá trị {{gia_tri_hd}}."),
            Cancel);

        Assert.True(created.IsSuccess);
        Assert.Equal("Hợp đồng dịch vụ phần mềm", created.Value.Name);
        Assert.Equal("Nguyễn Văn Chủ DN", created.Value.AuthorName);
        Assert.Equal(["ten_ben_a", "ten_ben_b", "ma_so_thue", "gia_tri_hd"], created.Value.Variables);

        Result<TemplateSummaryDto> updated = await _templateService.UpdateAsync(
            _tenantA,
            created.Value.Id,
            new SaveTemplateRequestDto(
                "Hợp đồng dịch vụ v2",
                "Đối tác: {{ten_doi_tac}} - Giá trị: {{tong_tien}}"),
            Cancel);

        Assert.True(updated.IsSuccess);
        Assert.Equal(["ten_doi_tac", "tong_tien"], updated.Value.Variables);

        Result deleted = await _templateService.DeleteAsync(_tenantA, created.Value.Id, Cancel);
        Assert.True(deleted.IsSuccess);

        Result<IReadOnlyList<TemplateSummaryDto>> listAfterDelete = await _templateService.ListAsync(_tenantA, Cancel);
        Assert.Empty(listAfterDelete.Value);
    }

    [Fact]
    public async Task Create_contract_is_blocked_until_creator_passes_ekyc()
    {
        Result<TemplateSummaryDto> tpl = await _templateService.CreateAsync(
            _tenantA, _ownerUserId, new SaveTemplateRequestDto("Mẫu", "Bên A: {{ten}}"), Cancel);
        var request = new CreateFromTemplateRequestDto(tpl.Value.Id, "Hợp đồng", new Dictionary<string, string> { ["ten"] = "A" });

        _identity.Verified = false;
        Result<CreatedContractResponseDto> blocked = await _contractService.CreateFromTemplateAsync(_tenantA, _ownerUserId, request, Cancel);
        Assert.Equal(IdentityErrors.IdentityNotVerified, blocked.Error);

        Result<CreatedContractResponseDto> blockedUpload = await _contractService.UploadDraftAsync(
            _tenantA, _ownerUserId, "Hợp đồng", "%PDF-1.4"u8.ToArray(), null, Cancel);
        Assert.Equal(IdentityErrors.IdentityNotVerified, blockedUpload.Error);

        _identity.Verified = true;
        Assert.True((await _contractService.CreateFromTemplateAsync(_tenantA, _ownerUserId, request, Cancel)).IsSuccess);
    }

    [Fact]
    public async Task Create_contract_from_template_renders_vietnamese_pdf_and_computes_sha256_TC19()
    {
        Result<TemplateSummaryDto> tpl = await _templateService.CreateAsync(
            _tenantA,
            _ownerUserId,
            new SaveTemplateRequestDto(
                "Mẫu hợp đồng kinh tế",
                "Bên thuê dịch vụ: {{ten_doi_tac}}\nMã số thuế: {{ma_so_thue}}\nTổng giá trị thanh toán: {{gia_tri_hd}}"),
            Cancel);

        // Thiếu biến -> báo lỗi MissingTemplateVariable
        Result<CreatedContractResponseDto> missingVar = await _contractService.CreateFromTemplateAsync(
            _tenantA,
            _ownerUserId,
            new CreateFromTemplateRequestDto(
                tpl.Value.Id,
                "Hợp đồng thiếu biến",
                new Dictionary<string, string> { ["ten_doi_tac"] = "Công ty TNHH Sao Mai" }),
            Cancel);
        Assert.True(missingVar.IsFailure);
        Assert.Equal(ContractErrors.MissingTemplateVariable.Code, missingVar.Error.Code);

        // Điền đủ biến -> sinh PDF thành công (TC19)
        Result<CreatedContractResponseDto> draft = await _contractService.CreateFromTemplateAsync(
            _tenantA,
            _ownerUserId,
            new CreateFromTemplateRequestDto(
                tpl.Value.Id,
                "Hợp đồng cung cấp Chữ Tín 2026",
                new Dictionary<string, string>
                {
                    ["ten_doi_tac"] = "Công ty Cổ phần Thương mại Đại Việt",
                    ["ma_so_thue"] = "0108889999",
                    ["gia_tri_hd"] = "250.000.000 VND"
                }),
            Cancel);

        Assert.True(draft.IsSuccess);

        Contract? storedContract = await _store.FindByIdAsync(_tenantA, draft.Value.ContractId, Cancel);
        Assert.NotNull(storedContract);
        Assert.Equal(ContractStatus.Draft, storedContract.Status);
        Assert.Equal(64, storedContract.OriginalFileHash.Length);

        byte[]? pdfBytes = await _fileStorage.ReadAsync(storedContract.StorageKey, Cancel);
        Assert.NotNull(pdfBytes);
        Assert.Equal(storedContract.OriginalFileHash, Convert.ToHexStringLower(SHA256.HashData(pdfBytes)));

        // Đọc text từ PDF bằng iText để kiểm chứng nội dung biến tiếng Việt đã điền (TC19)
        using MemoryStream ms = new(pdfBytes);
        using PdfReader reader = new(ms);
        using PdfDocument pdfDoc = new(reader);
        string extractedText = PdfTextExtractor.GetTextFromPage(pdfDoc.GetFirstPage());

        Assert.Contains("0108889999", extractedText);
        Assert.Contains("250.000.000 VND", extractedText);
        Assert.Contains("Đại Việt", extractedText);
    }

    [Fact]
    public async Task Upload_pdf_validates_format_and_stores_sha256_hash_CON02()
    {
        // File không phải PDF -> từ chối
        byte[] fakeBytes = Encoding.UTF8.GetBytes("Not a valid PDF file");
        Result<CreatedContractResponseDto> invalid = await _contractService.UploadDraftAsync(
            _tenantA,
            _ownerUserId,
            "Hợp đồng lỗi",
            fakeBytes,
            null, Cancel);
        Assert.True(invalid.IsFailure);
        Assert.Equal(ContractErrors.InvalidPdfFile.Code, invalid.Error.Code);

        // File PDF hợp lệ -> lưu và tính đúng SHA-256
        byte[] validPdf = _pdfGenerator.RenderTemplateToPdf(
            "Hợp đồng tải lên",
            "HD-2026-0001",
            "Nội dung hợp đồng tải lên",
            _clock.GetUtcNow());

        Result<CreatedContractResponseDto> uploaded = await _contractService.UploadDraftAsync(
            _tenantA,
            _ownerUserId,
            "Hợp đồng tải lên hợp lệ",
            validPdf,
            null, Cancel);

        Assert.True(uploaded.IsSuccess);
        Contract? contract = await _store.FindByIdAsync(_tenantA, uploaded.Value.ContractId, Cancel);
        Assert.NotNull(contract);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(validPdf)), contract.OriginalFileHash);
    }

    [Fact]
    public async Task Upload_rejects_pdf_that_already_has_a_digital_signature_TC25()
    {
        byte[] unsigned = _pdfGenerator.RenderTemplateToPdf("HĐ", "HD-SIGNED", "Nội dung.", _clock.GetUtcNow());

        async Task<byte[]> SignAsync(TestPki pki)
        {
            var credential = await pki.Certificates.IssueAsync(
                new TrustSign.Application.Modules.Pki.SignerSubject("Người Ký", "ky@a.vn", null, _tenantA, Guid.NewGuid(), Guid.NewGuid()), Cancel);
            SignatureStamp stamp = new(1, 60, 100, 150, 50, "Người Ký", _clock.GetUtcNow(), Convert.FromBase64String(RealPngBase64));
            return _pdfGenerator.SignPades(unsigned, new PadesSignRequest(stamp, 0, "Signature1", credential, "Thử"));
        }

        Assert.True((await _contractService.CheckUploadAsync(unsigned, Cancel)).IsSuccess);

        (byte[] Pdf, Error Expected)[] cases =
        [
            (await SignAsync(_pki), ContractErrors.PdfSignedBySystem),
            (await SignAsync(new TestPki(_clock)), ContractErrors.PdfAlreadySigned),
        ];
        foreach ((byte[] pdf, Error expected) in cases)
        {
            Assert.Equal(expected, (await _contractService.CheckUploadAsync(pdf, Cancel)).Error);
            // Bước lưu nháp cũng phải tự chặn, không dựa vào việc giao diện đã gọi kiểm trước.
            Assert.Equal(expected, (await _contractService.UploadDraftAsync(_tenantA, _ownerUserId, "File đã ký", pdf, null, Cancel)).Error);
        }

        var list = await _contractService.ListAsync(_tenantA, _ownerUserId, TenantRole.TenantOwner, null, null, Cancel);
        Assert.Empty(list.Value);
    }

    [Fact]
    public async Task Create_draft_with_invalid_signer_saves_nothing_and_names_the_recipient()
    {
        byte[] pdf = _pdfGenerator.RenderTemplateToPdf("HĐ", "HD-03", "Nội dung", _clock.GetUtcNow());

        Result<CreatedContractResponseDto> result = await _contractService.UploadDraftAsync(
            _tenantA,
            _ownerUserId,
            "Hợp đồng có email sai",
            pdf,
            [
                new SetSignerItemDto("Nguyễn Văn A", "a@partner.vn", Order: 1),
                new SetSignerItemDto("Trần Thị B", "b @partner.vn", Order: 2)
            ],
            Cancel);

        Assert.True(result.IsFailure);
        Assert.Equal("Contract.InvalidSignerEmail", result.Error.Code);
        Assert.Contains("Người nhận thứ 2", result.Error.Message);

        var list = await _contractService.ListAsync(_tenantA, _ownerUserId, TenantRole.TenantOwner, null, null, Cancel);
        Assert.Empty(list.Value);
        Assert.Empty(Directory.Exists(_tempStorageDir)
            ? Directory.GetFiles(_tempStorageDir, "*", SearchOption.AllDirectories)
            : []);
    }

    [Fact]
    public async Task Create_draft_with_valid_signers_stores_them_in_one_call()
    {
        byte[] pdf = _pdfGenerator.RenderTemplateToPdf("HĐ", "HD-04", "Nội dung", _clock.GetUtcNow());

        Result<CreatedContractResponseDto> result = await _contractService.UploadDraftAsync(
            _tenantA,
            _ownerUserId,
            "Hợp đồng kèm người nhận",
            pdf,
            [
                new SetSignerItemDto("Nguyễn Văn A", "a@partner.vn", Order: 1),
                new SetSignerItemDto("Trần Thị B", "b@partner.vn", Order: 2)
            ],
            Cancel);

        Assert.True(result.IsSuccess);
        Contract? contract = await _store.FindByIdAsync(_tenantA, result.Value.ContractId, Cancel);
        Assert.NotNull(contract);
        Assert.Equal(ContractStatus.Draft, contract.Status);
        Assert.Equal(["a@partner.vn", "b@partner.vn"], contract.Signers.OrderBy(s => s.SignOrder).Select(s => s.Email));
    }

    [Fact]
    public async Task Draft_can_be_cancelled_once()
    {
        byte[] pdf = _pdfGenerator.RenderTemplateToPdf("HĐ nháp", "HD-02", "Nội dung", _clock.GetUtcNow());
        Result<CreatedContractResponseDto> draft = await _contractService.UploadDraftAsync(_tenantA, _ownerUserId, "Hợp đồng nháp", pdf, null, Cancel);

        Assert.True((await _contractService.CancelAsync(_tenantA, _ownerUserId, TenantRole.TenantOwner, draft.Value.ContractId, Cancel)).IsSuccess);
        Result again = await _contractService.CancelAsync(_tenantA, _ownerUserId, TenantRole.TenantOwner, draft.Value.ContractId, Cancel);
        Assert.Equal(ContractErrors.ContractCannotCancel.Code, again.Error.Code);
    }

    [Fact]
    public async Task Set_signers_and_send_contract_consumes_quota_and_notifies_first_signer_CON05_CON06()
    {
        UseCompanySigner("a@partner.vn");
        byte[] validPdf = _pdfGenerator.RenderTemplateToPdf("HĐ 1", "HD-01", "Nội dung", _clock.GetUtcNow());
        Result<CreatedContractResponseDto> draft = await _contractService.UploadDraftAsync(
            _tenantA,
            _ownerUserId,
            "Hợp đồng dịch vụ A-B",
            validPdf,
            null, Cancel);

        // Cấu hình vượt quá 6 người ký -> báo lỗi
        List<SetSignerItemDto> sevenSigners = Enumerable.Range(1, 7)
            .Select(i => new SetSignerItemDto($"Người ký {i}", $"s{i}@test.vn", i))
            .ToList();
        Result tooMany = await _contractService.SetSignersAsync(
            _tenantA,
            _ownerUserId,
            TenantRole.TenantOwner,
            draft.Value.ContractId,
            new SetSignersRequestDto(sevenSigners),
            Cancel);
        Assert.True(tooMany.IsFailure);
        Assert.Equal(ContractErrors.InvalidSigners.Code, tooMany.Error.Code);

        // Cấu hình 2 người ký hợp lệ
        Result setOk = await _contractService.SetSignersAsync(
            _tenantA,
            _ownerUserId,
            TenantRole.TenantOwner,
            draft.Value.ContractId,
            new SetSignersRequestDto(
            [
                new SetSignerItemDto("Nguyễn Văn A", "a@partner.vn", Order: 1),
                new SetSignerItemDto("Trần Thị B", "b@partner.vn", Order: 2)
            ]),
            Cancel);
        Assert.True(setOk.IsSuccess);

        // Gửi ký: trừ 1 lượt hạn mức, chuyển sang Pending, kích hoạt lượt ký người #1 và gửi email
        DateTimeOffset dueAt = _clock.GetUtcNow().AddDays(7);
        Result sendOk = await _contractService.SendForSigningAsync(
            _tenantA,
            _ownerUserId,
            TenantRole.TenantOwner,
            draft.Value.ContractId,
            new SendContractRequestDto(dueAt),
            Cancel);

        Assert.True(sendOk.IsSuccess);
        Assert.Equal(1, _quota.ConsumedCount);
        Assert.NotNull(_emails.LastSent);
        Assert.Equal("a@partner.vn", _emails.LastSent.To);

        Result<ContractDetailDto> detail = await _contractService.GetByIdAsync(
            _tenantA,
            _ownerUserId,
            TenantRole.TenantOwner,
            draft.Value.ContractId,
            Cancel);

        Assert.True(detail.IsSuccess);
        Assert.Equal(ContractStatus.Pending.ToString(), detail.Value.Status);
        Assert.Equal("Nguyễn Văn A", detail.Value.CurrentSigner);
        Assert.Equal(SignerStatus.Current.ToString(), detail.Value.Signers[0].Status);
        Assert.Equal(SignerStatus.Waiting.ToString(), detail.Value.Signers[1].Status);

        // Gửi lại lời mời: email đi tới người đang tới lượt
        _emails.LastSent = null;
        Result remind = await _contractService.RemindCurrentSignerAsync(_tenantA, _ownerUserId, TenantRole.TenantOwner, draft.Value.ContractId, Cancel);
        Assert.True(remind.IsSuccess);
        Assert.Equal("a@partner.vn", _emails.LastSent?.To);
    }

    [Fact]
    public void SetSignersRequestDto_deserializes_from_json_with_string_role()
    {
        var options = new System.Text.Json.JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
        };

        string json = "{\"signers\":[{\"fullName\":\"Huỳnh Tấn Huy\",\"email\":\"huynhtanlenlb@gmail.com\",\"order\":1,\"pageNumber\":2,\"boxX\":81,\"boxY\":449,\"boxWidth\":160,\"boxHeight\":64,\"role\":\"Signer\"}]}";

        SetSignersRequestDto? dto = System.Text.Json.JsonSerializer.Deserialize<SetSignersRequestDto>(json, options);

        Assert.NotNull(dto);
        Assert.Single(dto.Signers);
        Assert.Equal("Huỳnh Tấn Huy", dto.Signers[0].FullName);
        Assert.Equal(RecipientRole.Signer, dto.Signers[0].Role);
    }

    [Fact]
    public async Task Send_contract_rolls_back_to_draft_when_quota_exceeded_TC15_TC21()
    {
        UseCompanySigner("c@partner.vn");
        byte[] validPdf = _pdfGenerator.RenderTemplateToPdf("HĐ 2", "HD-02", "Nội dung", _clock.GetUtcNow());
        Result<CreatedContractResponseDto> draft = await _contractService.UploadDraftAsync(
            _tenantA,
            _ownerUserId,
            "Hợp đồng vượt hạn mức",
            validPdf,
            null, Cancel);

        await _contractService.SetSignersAsync(
            _tenantA,
            _ownerUserId,
            TenantRole.TenantOwner,
            draft.Value.ContractId,
            new SetSignersRequestDto([new SetSignerItemDto("Lê Văn C", "c@partner.vn", 1)]),
            Cancel);

        // Giả lập hết hạn mức ký trong tháng
        _quota.NextResult = SubscriptionErrors.QuotaExceeded;

        Result sendFail = await _contractService.SendForSigningAsync(
            _tenantA,
            _ownerUserId,
            TenantRole.TenantOwner,
            draft.Value.ContractId,
            new SendContractRequestDto(_clock.GetUtcNow().AddDays(5)),
            Cancel);

        Assert.True(sendFail.IsFailure);
        Assert.Equal(SubscriptionErrors.QuotaExceeded.Code, sendFail.Error.Code);

        // Hợp đồng phải được rollback về trạng thái Draft (CON-06, TC15)
        Result<ContractDetailDto> detail = await _contractService.GetByIdAsync(
            _tenantA,
            _ownerUserId,
            TenantRole.TenantOwner,
            draft.Value.ContractId,
            Cancel);

        Assert.Equal(ContractStatus.Draft.ToString(), detail.Value.Status);
        Assert.Null(detail.Value.SentAt);
    }

    [Fact]
    public async Task Verification_by_file_and_by_code_and_tenant_stats_F12_RPT01()
    {
        UseCompanySigner("k1@a.vn");
        byte[] original = _pdfGenerator.RenderTemplateToPdf("HĐ", "HD-VERIFY", "Điều 2. Giá trị: 10.000.000 VND.", _clock.GetUtcNow());
        Guid contractId = (await _contractService.UploadDraftAsync(
            _tenantA, _ownerUserId, "Hợp đồng xác minh", original,
            [
                new SetSignerItemDto("Ký Một", "k1@a.vn", 1, PageNumber: 1, BoxX: 60, BoxY: 100, BoxWidth: 150, BoxHeight: 50, Organization: "Công ty A"),
                new SetSignerItemDto("Ký Hai", "k2@b.vn", 2, PageNumber: 1, BoxX: 300, BoxY: 100, BoxWidth: 150, BoxHeight: 50),
            ],
            Cancel)).Value.ContractId;
        Assert.True((await _contractService.SendForSigningAsync(
            _tenantA, _ownerUserId, TenantRole.TenantOwner, contractId, new SendContractRequestDto(_clock.GetUtcNow().AddDays(3)), Cancel)).IsSuccess);
        Contract contract = (await ((IContractRepository)_store).FindByIdAsync(_tenantA, contractId, Cancel))!;
        Assert.True((await _contractService.ProcessSignOrApproveAsync(contractId, contract.Signers[0].Id, TestSignaturePng, true, Cancel)).IsSuccess);
        Assert.True((await _contractService.ProcessSignOrApproveAsync(contractId, contract.Signers[1].Id, TestSignaturePng, true, Cancel)).IsSuccess);
        byte[] signed = (await _fileStorage.ReadAsync(contract.SignedStorageKey, Cancel))!;

        ISubscriptionService subscriptions = Stub.Create<ISubscriptionService>(new()
        {
            ["GetCurrentSubscriptionAsync"] = _ => Task.FromResult<Result<CurrentSubscriptionDto>>(
                new CurrentSubscriptionDto(Guid.NewGuid(), "Cơ bản", 0, 30, "Active", _clock.GetUtcNow().AddDays(30), 3, 10)),
        });
        ContractInsightService insight = new(_store, _fileStorage, _pki.Verifier, _audit, subscriptions, _clock);

        // File gốc từ hệ thống: hợp lệ, nhận ra đúng hợp đồng, nhật ký nguyên vẹn.
        VerifyResultDto valid = await insight.VerifyFileAsync(signed, Cancel);
        Assert.Equal("Valid", valid.Outcome);
        Assert.Equal(contract.Code, valid.ContractCode);
        Assert.Equal(["Ký Một", "Ký Hai"], valid.Signatures.Select(x => x.SignerName));
        Assert.All(valid.Signatures, x => Assert.True(x.Intact));
        Assert.Equal("Công ty A", valid.Signatures[0].Organization);
        Assert.NotEmpty(valid.Events);
        Assert.All(valid.Events, e => Assert.True(e.Ok));

        // Sửa 1 byte trong vùng mà chữ ký bảo vệ: vẫn nhận ra hợp đồng (qua serial chứng thư) nhưng báo bị sửa.
        byte[] tampered = (byte[])signed.Clone();
        tampered[Encoding.ASCII.GetString(tampered).IndexOf("/Producer", StringComparison.Ordinal) + 3] ^= 0x01;
        VerifyResultDto broken = await insight.VerifyFileAsync(tampered, Cancel);
        Assert.Equal("Tampered", broken.Outcome);
        Assert.Equal(contract.Code, broken.ContractCode);

        Assert.Equal("Signature", valid.MatchedBy);
        Assert.False(valid.ChangedAfterSigning);
        Assert.Equal(("Completed", 2, 2), (valid.ContractStatus, valid.SignedCount, valid.SignerCount));

        // PDF không có chữ ký của Chữ Tín và không trùng bản đã ký nào (bản gốc chưa ký không tính).
        Assert.Equal("NotFound", (await insight.VerifyFileAsync(original, Cancel)).Outcome);

        // Hợp đồng ký trước khi có PAdES: file chỉ có hình chữ ký, nhận ra nhờ trùng mã băm bản đã ký đã lưu.
        byte[] legacy = _pdfGenerator.RenderTemplateToPdf("HĐ cũ", "HD-OLD", "Ký bằng hình, chưa có PAdES.", _clock.GetUtcNow());
        contract.RecordSignedFile(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(legacy)));
        VerifyResultDto byHash = await insight.VerifyFileAsync(legacy, Cancel);
        Assert.Equal(("Valid", "FileHash", contract.Code), (byHash.Outcome, byHash.MatchedBy, byHash.ContractCode));
        Assert.Empty(byHash.Signatures);
        legacy[^20] ^= 0x01;
        Assert.Equal("NotFound", (await insight.VerifyFileAsync(legacy, Cancel)).Outcome);

        // Tra theo mã chỉ trong doanh nghiệp sở hữu.
        Assert.Equal("Valid", (await insight.VerifyByCodeAsync(_tenantA, contract.Code.ToLowerInvariant(), Cancel)).Value.Outcome);
        Assert.Equal(ContractErrors.ContractNotFound, (await insight.VerifyByCodeAsync(_tenantB, contract.Code, Cancel)).Error);

        TenantStatsDto stats = await insight.GetTenantStatsAsync(_tenantA, _ownerUserId, TenantRole.TenantOwner, Cancel);
        Assert.Equal(1, stats.TotalContracts);
        Assert.Equal(1, stats.CompletedThisMonth);
        Assert.Equal(0, stats.Pending);
        Assert.Equal((3, 10), (stats.QuotaUsed, stats.QuotaLimit));
        Assert.Equal(6, stats.Monthly.Count);
        Assert.Equal(1, stats.Monthly[^1].Count);
        Assert.Equal([new StatusCountDto("Completed", 1)], stats.ByStatus);
    }

    [Fact]
    public async Task Each_signature_is_appended_as_a_pades_revision_and_earlier_signatures_stay_valid()
    {
        UseCompanySigner("k1@a.vn");
        byte[] original = _pdfGenerator.RenderTemplateToPdf("HĐ", "HD-STAMP", "Nội dung", _clock.GetUtcNow());
        Guid contractId = (await _contractService.UploadDraftAsync(
            _tenantA, _ownerUserId, "Hợp đồng đóng chữ ký", original,
            [
                new SetSignerItemDto("Ký Một", "k1@a.vn", 1, PageNumber: 1, BoxX: 60, BoxY: 100, BoxWidth: 150, BoxHeight: 50),
                new SetSignerItemDto("Ký Hai", "k2@b.vn", 2, PageNumber: 1, BoxX: 300, BoxY: 100, BoxWidth: 150, BoxHeight: 50),
            ],
            Cancel)).Value.ContractId;
        Assert.True((await _contractService.SendForSigningAsync(
            _tenantA, _ownerUserId, TenantRole.TenantOwner, contractId, new SendContractRequestDto(_clock.GetUtcNow().AddDays(3)), Cancel)).IsSuccess);

        IContractRepository repo = _store;
        Contract contract = (await repo.FindByIdAsync(_tenantA, contractId, Cancel))!;
        string originalHash = contract.OriginalFileHash;
        Assert.False(contract.HasSignedFile);

        Assert.True((await _contractService.ProcessSignOrApproveAsync(contractId, contract.Signers[0].Id, TestSignaturePng, true, Cancel)).IsSuccess);

        Assert.True(contract.HasSignedFile);
        byte[] afterFirst = (await _fileStorage.ReadAsync(contract.SignedStorageKey, Cancel))!;
        Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(afterFirst)), contract.CurrentFileHash);
        Assert.Equal(PagesOf(original), PagesOf(afterFirst));
        Assert.True(Assert.Single(await _pki.Verifier.InspectAsync(afterFirst, Cancel)).Valid);

        Assert.True((await _contractService.ProcessSignOrApproveAsync(contractId, contract.Signers[1].Id, TestSignaturePng, true, Cancel)).IsSuccess);

        byte[] final = (await _fileStorage.ReadAsync(contract.SignedStorageKey, Cancel))!;
        Assert.Equal(PagesOf(original), PagesOf(final));
        // Revision 2 nối sau revision 1: file sau là file trước cộng thêm phần đuôi, nên chữ ký Một vẫn còn hiệu lực.
        Assert.Equal(afterFirst, final[..afterFirst.Length]);
        IReadOnlyList<TrustSign.Application.Modules.Pki.PdfSignatureInfo> signatures = await _pki.Verifier.InspectAsync(final, Cancel);
        Assert.Equal(["Ký Một", "Ký Hai"], signatures.Select(x => x.SignerName));
        Assert.All(signatures, x => Assert.True(x.Valid));
        Assert.Equal(2, _pki.Repository.Issued.Count);

        ContractDetailDto shown = (await _contractService.GetByIdAsync(_tenantA, _ownerUserId, TenantRole.TenantOwner, contractId, Cancel)).Value;
        Assert.Equal(["k1@a.vn", "k2@b.vn"], shown.Signatures.Select(x => x.SignerEmail));
        Assert.All(shown.Signatures, x => Assert.True(x.Valid));

        // Bản gốc và mã băm gốc không bao giờ đổi; người xem tài liệu qua liên kết nhận bản đã ký.
        Assert.Equal(originalHash, contract.OriginalFileHash);
        Assert.Equal(original, await _fileStorage.ReadAsync(contract.StorageKey, Cancel));
        string docUrl = new HmacMediaSigner(Options.Create(new MediaOptions
        {
            StorageRootPath = Path.GetTempPath(),
            PublicApiBaseUrl = "http://localhost:5050",
            TokenSecret = "test_hmac_secret_key_for_document_tokens_2026",
            UrlLifetimeMinutes = 30
        })).CreateDocumentUrl(_tenantA, contractId, _clock.GetUtcNow());
        string token = Uri.UnescapeDataString(docUrl[(docUrl.IndexOf("token=", StringComparison.Ordinal) + 6)..]);
        Result<byte[]> served = await _contractService.GetDocumentBytesByTokenAsync(contractId, token, Cancel);
        Assert.Equal(final, served.Value);
    }

    [Fact]
    public async Task Signature_that_only_looks_like_a_png_is_refused_and_nothing_is_signed()
    {
        UseCompanySigner("k1@a.vn");
        byte[] pdf = _pdfGenerator.RenderTemplateToPdf("HĐ", "HD-BADPNG", "Nội dung", _clock.GetUtcNow());
        Guid contractId = (await _contractService.UploadDraftAsync(
            _tenantA, _ownerUserId, "Chữ ký giả", pdf,
            [new SetSignerItemDto("Ký Một", "k1@a.vn", 1, PageNumber: 1, BoxX: 60, BoxY: 100, BoxWidth: 150, BoxHeight: 50)],
            Cancel)).Value.ContractId;
        await _contractService.SendForSigningAsync(
            _tenantA, _ownerUserId, TenantRole.TenantOwner, contractId, new SendContractRequestDto(_clock.GetUtcNow().AddDays(3)), Cancel);
        IContractRepository repo = _store;
        Contract contract = (await repo.FindByIdAsync(_tenantA, contractId, Cancel))!;
        string fake = "data:image/png;base64," + Convert.ToBase64String([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4]);

        Result result = await _contractService.ProcessSignOrApproveAsync(contractId, contract.Signers[0].Id, fake, true, Cancel);

        Assert.Equal(SigningErrors.SignatureImageInvalid, result.Error);
        Assert.Equal(SignerStatus.Current, contract.Signers[0].Status);
        Assert.False(contract.HasSignedFile);
    }

    private static int PagesOf(byte[] pdf)
    {
        using iText.Kernel.Pdf.PdfDocument doc = new(new iText.Kernel.Pdf.PdfReader(new MemoryStream(pdf)));
        return doc.GetNumberOfPages();
    }



    [Fact]
    public async Task Completion_email_goes_once_to_a_person_who_is_both_creator_and_signer()
    {
        UseCompanySigner("owner@chutin.vn");
        byte[] pdf = _pdfGenerator.RenderTemplateToPdf("HĐ", "HD-DUP", "Nội dung", _clock.GetUtcNow());
        Guid contractId = (await _contractService.UploadDraftAsync(
            _tenantA, _ownerUserId, "Người tạo cũng ký", pdf,
            [new SetSignerItemDto("Chủ DN", "OWNER@chutin.vn", 1, PageNumber: 1, BoxX: 60, BoxY: 100, BoxWidth: 150, BoxHeight: 50)],
            Cancel)).Value.ContractId;
        await _contractService.SendForSigningAsync(
            _tenantA, _ownerUserId, TenantRole.TenantOwner, contractId, new SendContractRequestDto(_clock.GetUtcNow().AddDays(3)), Cancel);
        IContractRepository repo = _store;
        Contract contract = (await repo.FindByIdAsync(_tenantA, contractId, Cancel))!;

        await _contractService.ProcessSignOrApproveAsync(contractId, contract.Signers[0].Id, TestSignaturePng, true, Cancel);

        Assert.Single(_emails.All, m => m.Subject.Contains("Hợp đồng đã hoàn tất", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Unverified_tenant_can_draft_but_cannot_send_until_verified()
    {
        UseCompanySigner("c@partner.vn");
        byte[] pdf = _pdfGenerator.RenderTemplateToPdf("HĐ", "HD-NV", "Nội dung", _clock.GetUtcNow());
        Guid contractId = (await _contractService.UploadDraftAsync(
            _tenantA, _ownerUserId, "Hợp đồng chờ xác thực", pdf,
            [new SetSignerItemDto("Lê Văn C", "c@partner.vn", 1, PageNumber: 1, BoxX: 60, BoxY: 60, BoxWidth: 150, BoxHeight: 50)],
            Cancel)).Value.ContractId;
        var send = new SendContractRequestDto(_clock.GetUtcNow().AddDays(5));

        _tenantVerified.Verified = false;
        Result blocked = await _contractService.SendForSigningAsync(
            _tenantA, _ownerUserId, TenantRole.TenantOwner, contractId, send, Cancel);

        Assert.Equal(TenantVerificationErrors.TenantNotVerified.Code, blocked.Error.Code);
        Assert.Equal(0, _quota.ConsumedCount);

        _tenantVerified.Verified = true;
        Result sent = await _contractService.SendForSigningAsync(
            _tenantA, _ownerUserId, TenantRole.TenantOwner, contractId, send, Cancel);

        Assert.True(sent.IsSuccess);
    }

    [Fact]
    public async Task Cross_tenant_isolation_blocks_reading_or_modifying_other_tenant_contracts_TC10_TC14()
    {
        byte[] validPdf = _pdfGenerator.RenderTemplateToPdf("HĐ A", "HD-A", "Mật", _clock.GetUtcNow());
        Result<CreatedContractResponseDto> createdInA = await _contractService.UploadDraftAsync(
            _tenantA,
            _ownerUserId,
            "Hợp đồng nội bộ DN A",
            validPdf,
            null, Cancel);

        // Doanh nghiệp B truy cập mã hợp đồng của Doanh nghiệp A -> 404 NotFound (TC10, TC14)
        Result<ContractDetailDto> readFromB = await _contractService.GetByIdAsync(
            _tenantB,
            _ownerUserId,
            TenantRole.TenantOwner,
            createdInA.Value.ContractId,
            Cancel);

        Assert.True(readFromB.IsFailure);
        Assert.Equal(ErrorType.NotFound, readFromB.Error.Type);
        Assert.Equal(ContractErrors.ContractNotFound.Code, readFromB.Error.Code);
    }

    [Fact]
    public async Task Account_creates_from_one_off_content_without_saving_a_template()
    {
        Result<CreatedContractResponseDto> draft = await _contractService.CreateFromTemplateAsync(
            _tenantA,
            _ownerUserId,
            new CreateFromTemplateRequestDto(
                null, "Hợp đồng từ kho mẫu", new Dictionary<string, string> { ["ten"] = "Công ty Sao Mai" },
                Content: "Bên B của hợp đồng này là {{ten}}."),
            Cancel);

        Assert.True(draft.IsSuccess);
        Assert.Null((await _store.FindByIdAsync(_tenantA, draft.Value.ContractId, Cancel))!.TemplateId);
        Assert.Empty((await _templateService.ListAsync(_tenantA, Cancel)).Value);

        Result<CreatedContractResponseDto> missing = await _contractService.CreateFromTemplateAsync(
            _tenantA,
            _ownerUserId,
            new CreateFromTemplateRequestDto(null, "Thiếu biến", null, Content: "Bên B là {{ten}}."),
            Cancel);
        Assert.Equal(ContractErrors.MissingTemplateVariable, missing.Error);
    }

    [Fact]
    public async Task List_shows_the_second_signer_as_the_partner()
    {
        byte[] pdf = _pdfGenerator.RenderTemplateToPdf("HĐ", "HD-DT", "Nội dung", _clock.GetUtcNow());
        await _contractService.UploadDraftAsync(
            _tenantA, _ownerUserId, "Hợp đồng hai bên", pdf,
            [
                new SetSignerItemDto("Người Duyệt", "duyet@chutin.vn", 1, Role: RecipientRole.Approver),
                new SetSignerItemDto("Đại Diện Bên A", "a@chutin.vn", 2),
                new SetSignerItemDto("Đối Tác Bên B", "b@partner.vn", 3),
            ],
            Cancel);

        Result<IReadOnlyList<ContractListItemDto>> list = await _contractService.ListAsync(
            _tenantA, _ownerUserId, TenantRole.TenantOwner, query: null, status: null, Cancel);

        Assert.Equal("Đối Tác Bên B", Assert.Single(list.Value).Partner);
    }

    [Fact]
    public async Task Contract_without_signer_role_is_rejected_with_validation_error()
    {
        byte[] validPdf = _pdfGenerator.RenderTemplateToPdf("HĐ", "HD-NOSIGNER", "Nội dung", _clock.GetUtcNow());
        Result<CreatedContractResponseDto> draft = await _contractService.UploadDraftAsync(
            _tenantA,
            _ownerUserId,
            "Hợp đồng không có Signer",
            validPdf,
            null, Cancel);

        Result setSignersResult = await _contractService.SetSignersAsync(
            _tenantA,
            _ownerUserId,
            TenantRole.TenantOwner,
            draft.Value.ContractId,
            new SetSignersRequestDto([
                new SetSignerItemDto("Người Duyệt 1", "approver1@domain.vn", 1, Role: RecipientRole.Approver),
                new SetSignerItemDto("Người Nhận Cc", "cc@domain.vn", 2, Role: RecipientRole.Cc)
            ]),
            Cancel);

        Assert.True(setSignersResult.IsFailure);
        Assert.Equal(ContractErrors.AtLeastOneSignerRequired, setSignersResult.Error);
    }

    [Fact]
    public async Task Sequential_flow_signer_approver_signer_advances_turn_and_notifies_cc_on_completion()
    {
        UseCompanySigner("signer1@company.vn");
        byte[] validPdf = _pdfGenerator.RenderTemplateToPdf("HĐ", "HD-FLOW", "Nội dung", _clock.GetUtcNow());
        Result<CreatedContractResponseDto> draft = await _contractService.UploadDraftAsync(
            _tenantA,
            _ownerUserId,
            "Hợp đồng luồng phức hợp",
            validPdf,
            null, Cancel);

        Guid contractId = draft.Value.ContractId;

        // Cấu hình: Signer 1 -> Approver 2 -> Signer 3 -> Cc 4
        Result setSigners = await _contractService.SetSignersAsync(
            _tenantA,
            _ownerUserId,
            TenantRole.TenantOwner,
            contractId,
            new SetSignersRequestDto([
                new SetSignerItemDto("Nguyễn Văn Ký 1", "signer1@company.vn", 1, PageNumber: 1, BoxX: 100, BoxY: 100, BoxWidth: 150, BoxHeight: 50, Role: RecipientRole.Signer),
                new SetSignerItemDto("Trần Văn Duyệt 2", "approver2@company.vn", 2, Role: RecipientRole.Approver, Title: "Trưởng phòng"),
                new SetSignerItemDto("Lê Văn Ký 3", "signer3@company.vn", 3, PageNumber: 1, BoxX: 300, BoxY: 100, BoxWidth: 150, BoxHeight: 50, Role: RecipientRole.Signer, Organization: "Đối tác X", Title: "Giám đốc"),
                new SetSignerItemDto("Phạm Văn Theo Dõi 4", "cc4@company.vn", 4, Role: RecipientRole.Cc)
            ]),
            Cancel);
        Assert.True(setSigners.IsSuccess);

        // Gửi ký -> kích hoạt lượt #1 (Signer 1), gửi email cho Signer 1
        Result send = await _contractService.SendForSigningAsync(
            _tenantA,
            _ownerUserId,
            TenantRole.TenantOwner,
            contractId,
            new SendContractRequestDto(_clock.GetUtcNow().AddDays(3)),
            Cancel);
        Assert.True(send.IsSuccess);

        Result<ContractDetailDto> detail1 = await _contractService.GetByIdAsync(_tenantA, _ownerUserId, TenantRole.TenantOwner, contractId, Cancel);
        Assert.Equal(ContractStatus.Pending.ToString(), detail1.Value.Status);
        Assert.Equal(SignerStatus.Current.ToString(), detail1.Value.Signers[0].Status);
        Assert.Equal(SignerStatus.Waiting.ToString(), detail1.Value.Signers[1].Status);
        Assert.Equal(SignerStatus.Waiting.ToString(), detail1.Value.Signers[2].Status);
        Assert.Equal(SignerStatus.Waiting.ToString(), detail1.Value.Signers[3].Status);

        // Lấy danh sách ID signer từ database
        Contract contract = (await _store.FindByIdAsync(_tenantA, contractId, Cancel))!;
        ContractSigner s1 = contract.Signers.First(s => s.SignOrder == 1);
        ContractSigner s2 = contract.Signers.First(s => s.SignOrder == 2);
        ContractSigner s3 = contract.Signers.First(s => s.SignOrder == 3);
        ContractSigner s4 = contract.Signers.First(s => s.SignOrder == 4);

        // Lượt 1: Signer 1 ký -> chuyển lượt sang Approver 2
        Result noSignature = await _contractService.ProcessSignOrApproveAsync(contractId, s1.Id, null, true, Cancel);
        Assert.Equal(SigningErrors.SignatureImageInvalid, noSignature.Error);

        Result sign1 = await _contractService.ProcessSignOrApproveAsync(contractId, s1.Id, TestSignaturePng, true, Cancel);
        Assert.True(sign1.IsSuccess);
        Assert.NotNull(await _fileStorage.ReadAsync(s1.SignatureStorageKey!, Cancel));

        // Bấm ký lần 2: thành công nhưng không thêm sự kiện hay chuyển lượt (TC07)
        int eventsBefore = _audit.Events.Count;
        Result sign1Again = await _contractService.ProcessSignOrApproveAsync(contractId, s1.Id, TestSignaturePng, true, Cancel);
        Assert.True(sign1Again.IsSuccess);
        Assert.Equal(eventsBefore, _audit.Events.Count);

        Result<ContractDetailDto> detail2 = await _contractService.GetByIdAsync(_tenantA, _ownerUserId, TenantRole.TenantOwner, contractId, Cancel);
        Assert.Equal(ContractStatus.Signing.ToString(), detail2.Value.Status);
        Assert.Equal(SignerStatus.Signed.ToString(), detail2.Value.Signers[0].Status);
        Assert.Equal(SignerStatus.Current.ToString(), detail2.Value.Signers[1].Status);
        Assert.Equal(SignerStatus.Waiting.ToString(), detail2.Value.Signers[2].Status);

        // Lượt 2: Approver 2 duyệt -> chuyển lượt sang Signer 3
        Result approve2 = await _contractService.ProcessSignOrApproveAsync(contractId, s2.Id, null, true, Cancel);
        Assert.True(approve2.IsSuccess);

        Result<ContractDetailDto> detail3 = await _contractService.GetByIdAsync(_tenantA, _ownerUserId, TenantRole.TenantOwner, contractId, Cancel);
        Assert.Equal(SignerStatus.Signed.ToString(), detail3.Value.Signers[1].Status);
        Assert.Equal(SignerStatus.Current.ToString(), detail3.Value.Signers[2].Status);

        // Lượt 3: Signer 3 ký -> người ký/duyệt cuối cùng -> Hợp đồng hoàn tất (Completed), gửi email cho người nhận Cc (s4)
        Result sign3 = await _contractService.ProcessSignOrApproveAsync(contractId, s3.Id, TestSignaturePng, true, Cancel);
        Assert.True(sign3.IsSuccess);

        Result<ContractDetailDto> detailDone = await _contractService.GetByIdAsync(_tenantA, _ownerUserId, TenantRole.TenantOwner, contractId, Cancel);
        Assert.Equal(ContractStatus.Completed.ToString(), detailDone.Value.Status);
        Assert.Equal(SignerStatus.Signed.ToString(), detailDone.Value.Signers[2].Status);

        // Hoàn tất: mọi bên và người khởi tạo nhận đúng một thư kèm bản PDF đã ký, kể cả người ngoài doanh nghiệp và người Cc.
        List<EmailMessage> completed = _emails.All.Where(m => m.Subject.Contains("Hợp đồng đã hoàn tất", StringComparison.Ordinal)).ToList();
        Assert.Equal(
            ["approver2@company.vn", "cc4@company.vn", "owner@chutin.vn", "signer1@company.vn", "signer3@company.vn"],
            completed.Select(m => m.To).Order(StringComparer.Ordinal).ToArray());
        Assert.Equal(5, completed.Count);
        Assert.All(completed, m =>
        {
            Assert.NotNull(m.Attachment);
            Assert.EndsWith("-da-ky.pdf", m.Attachment!.FileName);
            Assert.Equal("application/pdf", m.Attachment.ContentType);
            Assert.True(m.Attachment.Content.AsSpan().StartsWith("%PDF-"u8));
        });
        // Chỉ người khởi tạo có liên kết vào hệ thống; người ngoài chỉ nhận bản đính kèm.
        Assert.Single(completed, m => m.HtmlBody.Contains("Xem trong hệ thống", StringComparison.Ordinal));

        // Dòng thời gian đọc từ chuỗi audit của chính hợp đồng này (AUD-01)
        Assert.Equal(
            ["Khởi tạo hợp đồng nháp", "Gửi hợp đồng đi ký", "Ký hợp đồng", "Duyệt hợp đồng", "Ký hợp đồng", "Hoàn tất hợp đồng"],
            detailDone.Value.Events.Select(e => e.Title));
        Assert.True(AuditEvent.VerifyChain(await _audit.ListForResourceAsync(_tenantA, "Contract", contractId.ToString(), Cancel)));
    }

    [Fact]
    public async Task Creator_is_told_after_each_turn_and_emails_print_vietnam_time()
    {
        Guid contractId = await SendTwoSignerContractAsync(dueAt: _clock.GetUtcNow().AddDays(3));

        // Hạn 03/11/2026 09:00 UTC là 16:00 giờ Việt Nam, giao diện cũng hiển thị 16:00.
        EmailMessage invite = Assert.Single(_emails.All, e => e.To == "gd@a.vn");
        Assert.Contains("03/11/2026 16:00", invite.HtmlBody);
        Assert.DoesNotContain("03/11/2026 09:00", invite.HtmlBody);

        Contract contract = (await _store.FindByIdAsync(_tenantA, contractId, Cancel))!;
        _clock.Current = _clock.Current.AddHours(1);
        Assert.True((await _contractService.ProcessSignOrApproveAsync(contractId, contract.Signers[0].Id, TestSignaturePng, true, Cancel)).IsSuccess);

        EmailMessage progress = Assert.Single(_emails.All, e => e.To == "owner@chutin.vn");
        Assert.Contains("Đã ký lượt #1", progress.Subject);
        string body = System.Net.WebUtility.HtmlDecode(progress.HtmlBody);
        Assert.Contains("Giám đốc A", body);
        Assert.Contains("Đối tác B", body);
        Assert.Contains("31/10/2026 17:00", body);
        Assert.Contains(_emails.All, e => e.To == "b@b.vn" && e.Subject.Contains("Mời ký"));
    }

    [Fact]
    public async Task Signing_without_agreeing_is_refused_and_the_log_records_the_agreement()
    {
        Guid contractId = await SendTwoSignerContractAsync(dueAt: _clock.GetUtcNow().AddDays(3));
        Contract contract = (await _store.FindByIdAsync(_tenantA, contractId, Cancel))!;

        Result refused = await _contractService.ProcessSignOrApproveAsync(contractId, contract.Signers[0].Id, TestSignaturePng, false, Cancel);
        Assert.Equal(SigningErrors.ConsentRequired, refused.Error);
        Assert.Equal(SignerStatus.Current, contract.Signers[0].Status);

        Assert.True((await _contractService.ProcessSignOrApproveAsync(contractId, contract.Signers[0].Id, TestSignaturePng, true, Cancel)).IsSuccess);
        ContractDetailDto detail = (await _contractService.GetByIdAsync(_tenantA, _ownerUserId, TenantRole.TenantOwner, contractId, Cancel)).Value;
        Assert.Contains(detail.Events, e => e.Title == "Ký hợp đồng" && e.Detail.Contains("đã đọc toàn bộ hợp đồng, đồng ý"));
    }

    [Fact]
    public async Task Expired_contract_emails_the_creator_with_the_vietnam_due_time()
    {
        Guid contractId = await SendTwoSignerContractAsync(dueAt: _clock.GetUtcNow().AddDays(3));
        _emails.All.Clear();

        Assert.Equal(0, await _contractService.ExpireDueAsync(Cancel));
        _clock.Current = _clock.Current.AddDays(4);
        Assert.Equal(1, await _contractService.ExpireDueAsync(Cancel));

        Contract contract = (await _store.FindByIdAsync(_tenantA, contractId, Cancel))!;
        Assert.Equal(ContractStatus.Expired, contract.Status);
        EmailMessage expired = Assert.Single(_emails.All);
        Assert.Equal("owner@chutin.vn", expired.To);
        Assert.Contains("hết hạn ký", expired.Subject);
        Assert.Contains("03/11/2026 16:00", expired.HtmlBody);

        Assert.Equal(0, await _contractService.ExpireDueAsync(Cancel));
    }

    [Fact]
    public async Task Contract_due_within_a_day_reminds_current_signer_and_creator_once()
    {
        await SendTwoSignerContractAsync(dueAt: _clock.GetUtcNow().AddDays(3));
        _emails.All.Clear();

        Assert.Equal(0, await _contractService.RemindDueSoonAsync(Cancel));
        Assert.Empty(_emails.All);

        _clock.Current = _clock.Current.AddDays(2).AddHours(1);
        Assert.Equal(1, await _contractService.RemindDueSoonAsync(Cancel));
        Assert.Equal(["gd@a.vn", "owner@chutin.vn"], _emails.All.Select(e => e.To));
        Assert.All(_emails.All, e => Assert.Contains("ắp hết hạn ký", e.Subject));
        Assert.All(_emails.All, e => Assert.Contains("03/11/2026 16:00", e.HtmlBody));
        Assert.Contains("/sign/", _emails.All[0].HtmlBody);

        Assert.Equal(0, await _contractService.RemindDueSoonAsync(Cancel));
        Assert.Equal(2, _emails.All.Count);
    }

    [Fact]
    public async Task Contract_sent_with_less_than_a_day_left_is_not_reminded_right_after_the_invitation()
    {
        await SendTwoSignerContractAsync(dueAt: _clock.GetUtcNow().AddHours(20));
        _emails.All.Clear();

        _clock.Current = _clock.Current.AddMinutes(10);
        Assert.Equal(0, await _contractService.RemindDueSoonAsync(Cancel));
        Assert.Empty(_emails.All);
    }

    private async Task<Guid> SendTwoSignerContractAsync(DateTimeOffset dueAt)
    {
        UseCompanySigner("gd@a.vn");
        byte[] pdf = _pdfGenerator.RenderTemplateToPdf("HĐ", "HD-TWO", "Nội dung", _clock.GetUtcNow());
        Guid contractId = (await _contractService.UploadDraftAsync(_tenantA, _ownerUserId, "HĐ hai bên", pdf, [
            new SetSignerItemDto("Giám đốc A", "gd@a.vn", 1, PageNumber: 1, BoxX: 60, BoxY: 60, BoxWidth: 150, BoxHeight: 50),
            new SetSignerItemDto("Đối tác B", "b@b.vn", 2, PageNumber: 1, BoxX: 350, BoxY: 60, BoxWidth: 150, BoxHeight: 50),
        ], Cancel)).Value.ContractId;
        Assert.True((await _contractService.SendForSigningAsync(_tenantA, _ownerUserId, TenantRole.TenantOwner, contractId, new SendContractRequestDto(dueAt), Cancel)).IsSuccess);
        return contractId;
    }

    [Fact]
    public async Task Coordinator_names_partner_signer_who_gets_invited_and_timeline_shows_coordination()
    {
        UseCompanySigner("gd@a.vn");
        byte[] pdf = _pdfGenerator.RenderTemplateToPdf("HĐ", "HD-COORD", "Nội dung", _clock.GetUtcNow());
        Guid contractId = (await _contractService.UploadDraftAsync(_tenantA, _ownerUserId, "HĐ điều phối", pdf, [
            new SetSignerItemDto("Giám đốc A", "gd@a.vn", 1, PageNumber: 1, BoxX: 60, BoxY: 60, BoxWidth: 150, BoxHeight: 50),
            new SetSignerItemDto("Đầu mối B", "tu@b.vn", 2, PageNumber: 1, BoxX: 350, BoxY: 60, BoxWidth: 150, BoxHeight: 50, Role: RecipientRole.Coordinator),
        ], Cancel)).Value.ContractId;
        Assert.True((await _contractService.SendForSigningAsync(_tenantA, _ownerUserId, TenantRole.TenantOwner, contractId, new SendContractRequestDto(_clock.GetUtcNow().AddDays(3)), Cancel)).IsSuccess);

        Contract contract = (await _store.FindByIdAsync(_tenantA, contractId, Cancel))!;
        Assert.True((await _contractService.ProcessSignOrApproveAsync(contractId, contract.Signers[0].Id, TestSignaturePng, true, Cancel)).IsSuccess);
        Assert.Contains(_emails.All, e => e.To == "tu@b.vn" && e.Subject.Contains("Mời điều phối"));

        Guid coordinatorId = contract.Signers.Single(s => s.Role == RecipientRole.Coordinator).Id;
        IReadOnlyList<SetSignerItemDto> partySide = [
            new SetSignerItemDto("Giám đốc B", "minh@b.vn", Role: RecipientRole.Signer),
        ];
        Assert.True((await _contractService.CoordinateAsync(contractId, coordinatorId, partySide, Cancel)).IsSuccess);
        Assert.Equal("minh@b.vn", _emails.LastSent!.To);
        Assert.Contains("Mời ký", _emails.LastSent.Subject);

        // Gửi lại lần hai (mất phản hồi) không chèn thêm người.
        Assert.True((await _contractService.CoordinateAsync(contractId, coordinatorId, partySide, Cancel)).IsSuccess);
        Assert.Equal(3, contract.Signers.Count);

        Result<ContractDetailDto> detail = await _contractService.GetByIdAsync(_tenantA, _ownerUserId, TenantRole.TenantOwner, contractId, Cancel);
        Assert.Equal(["Khởi tạo hợp đồng nháp", "Gửi hợp đồng đi ký", "Ký hợp đồng", "Điều phối người ký"], detail.Value.Events.Select(e => e.Title));
        Assert.Equal(["Signer", "Coordinator", "Signer"], detail.Value.Signers.Select(s => s.Role));
    }

    [Fact]
    public async Task Decline_stops_flow_logs_event_and_emails_creator()
    {
        UseCompanySigner("signer@company.vn");
        byte[] pdf = _pdfGenerator.RenderTemplateToPdf("HĐ", "HD-DECLINE", "Nội dung", _clock.GetUtcNow());
        Guid contractId = (await _contractService.UploadDraftAsync(
            _tenantA,
            _ownerUserId,
            "Hợp đồng bị từ chối",
            pdf,
            [new SetSignerItemDto("Nguyễn Văn Ký", "signer@company.vn", 1)],
            Cancel)).Value.ContractId;
        await _contractService.SendForSigningAsync(
            _tenantA, _ownerUserId, TenantRole.TenantOwner, contractId,
            new SendContractRequestDto(_clock.GetUtcNow().AddDays(3)), Cancel);
        Guid signerId = (await _store.FindByIdAsync(_tenantA, contractId, Cancel))!.Signers[0].Id;

        Result decline = await _contractService.DeclineAsync(contractId, signerId, "Sai giá trị hợp đồng", Cancel);

        Assert.True(decline.IsSuccess);
        Assert.Equal("owner@chutin.vn", _emails.LastSent!.To);
        Assert.Contains("bị từ chối", _emails.LastSent!.Subject);
        ContractDetailDto detail = (await _contractService.GetByIdAsync(_tenantA, _ownerUserId, TenantRole.TenantOwner, contractId, Cancel)).Value;
        Assert.Equal(ContractStatus.Declined.ToString(), detail.Status);
        Assert.Equal("Từ chối ký", detail.Events[^1].Title);
        Assert.Contains("Sai giá trị hợp đồng", detail.Events[^1].Detail);
    }


    private sealed class FakeClock(DateTimeOffset initial) : TimeProvider
    {
        public DateTimeOffset Current { get; set; } = initial;
        public override DateTimeOffset GetUtcNow() => Current;
    }

    private sealed class ConfigurableQuotaService : IQuotaService
    {
        public Result NextResult { get; set; } = Result.Success();
        public int ConsumedCount { get; private set; }

        public Task<bool> HasAvailableQuotaAsync(Guid tenantId, CancellationToken cancel = default) =>
            Task.FromResult(NextResult.IsSuccess);

        public Task<Result> ConsumeQuotaAsync(Guid tenantId, CancellationToken cancel = default)
        {
            if (NextResult.IsSuccess)
            {
                ConsumedCount++;
            }

            return Task.FromResult(NextResult);
        }
    }

    private sealed class RecordingEmailSender : IEmailSender
    {
        public EmailMessage? LastSent { get; set; }

        public List<EmailMessage> All { get; } = [];

        public Task SendAsync(EmailMessage message, CancellationToken cancel)
        {
            LastSent = message;
            All.Add(message);
            return Task.CompletedTask;
        }
    }

    private sealed class ToggleIdentityChecker : TrustSign.Application.Modules.Identity.IIdentityVerifiedChecker
    {
        public bool Verified { get; set; } = true;

        public Task<bool> IsVerifiedAsync(Guid userId, CancellationToken cancel) => Task.FromResult(Verified);

        public Task<string?> GetVerifiedFullNameAsync(Guid userId, CancellationToken cancel) =>
            Task.FromResult<string?>(Verified ? "Người đã xác minh" : null);
    }

    private sealed class ToggleTenantChecker : TrustSign.Application.Modules.Identity.ITenantVerifiedChecker
    {
        public bool Verified { get; set; } = true;

        public Task<bool> IsVerifiedAsync(Guid tenantId, CancellationToken cancel) => Task.FromResult(Verified);
    }

    /// <summary>Luồng hợp đồng chỉ đọc danh sách thành viên (để báo người duyệt).</summary>
    private sealed class FakeMembers : ITenantRepository
    {
        public List<Membership> All { get; } = [];

        public Task<IReadOnlyList<Membership>> GetMembersAsync(Guid tenantId, CancellationToken cancel) =>
            Task.FromResult<IReadOnlyList<Membership>>(All.Where(m => m.TenantId == tenantId).ToList());

        public Dictionary<Guid, Tenant> Tenants { get; } = [];

        public Task<Tenant?> FindByIdAsync(Guid tenantId, CancellationToken cancel) => Task.FromResult(Tenants.GetValueOrDefault(tenantId));
        public Task<bool> TaxCodeInUseAsync(string taxCode, Guid exceptTenantId, CancellationToken cancel) => throw new NotSupportedException();
        public Task<IReadOnlyList<UserTenantMembership>> GetUserTenantsAsync(Guid userId, CancellationToken cancel) => throw new NotSupportedException();
        public Task<Membership?> FindMembershipAsync(Guid tenantId, Guid userId, CancellationToken cancel) => throw new NotSupportedException();
        public Task AddTenantWithOwnerAsync(Tenant tenant, Membership ownerMembership, CancellationToken cancel) => throw new NotSupportedException();
        public Task SaveChangesAsync(CancellationToken cancel) => throw new NotSupportedException();
    }

    private sealed class InMemoryContractStore :
        IContractTemplateRepository,
        IContractRepository,
        IUserRepository,
        IUnitOfWork
    {
        private readonly List<ContractTemplate> _templates = [];
        private readonly List<Contract> _contracts = [];
        private readonly List<User> _users = [];

        public void SeedUser(Guid id, string fullName, string email)
        {
            User user = User.Register(email, fullName, "hash", DateTimeOffset.UtcNow);
            typeof(User).GetProperty(nameof(User.Id))!.SetValue(user, id);
            _users.Add(user);
        }

        // IUnitOfWork: Nếu lỗi nghiệp vụ, khôi phục trạng thái Draft như rollback DB
        public async Task<TResult> ExecuteInTransactionAsync<TResult>(Func<Task<TResult>> action, CancellationToken cancel)
            where TResult : Result
        {
            var snapshots = _contracts.ToDictionary(
                c => c.Id,
                c => (c.Status, c.SentAt, c.DueAt));

            TResult res = await action();
            if (res.IsFailure)
            {
                foreach (Contract c in _contracts)
                {
                    if (snapshots.TryGetValue(c.Id, out var snap))
                    {
                        typeof(Contract).GetProperty(nameof(Contract.Status))!.SetValue(c, snap.Status);
                        typeof(Contract).GetProperty(nameof(Contract.SentAt))!.SetValue(c, snap.SentAt);
                        typeof(Contract).GetProperty(nameof(Contract.DueAt))!.SetValue(c, snap.DueAt);
                    }
                }
            }

            return res;
        }

        // IContractTemplateRepository
        Task<IReadOnlyList<ContractTemplate>> IContractTemplateRepository.ListByTenantAsync(Guid tenantId, CancellationToken cancel) =>
            Task.FromResult<IReadOnlyList<ContractTemplate>>(
                _templates.Where(t => t.TenantId == tenantId).OrderByDescending(t => t.UpdatedAt).ToList());

        Task<ContractTemplate?> IContractTemplateRepository.FindByIdAsync(Guid tenantId, Guid templateId, CancellationToken cancel) =>
            Task.FromResult(_templates.FirstOrDefault(t => t.Id == templateId && t.TenantId == tenantId));

        public Task AddAsync(ContractTemplate template, CancellationToken cancel)
        {
            _templates.Add(template);
            return Task.CompletedTask;
        }

        public void Remove(ContractTemplate template) => _templates.Remove(template);

        // IContractRepository
        public Task<IReadOnlyList<Contract>> ListByTenantAsync(
            Guid tenantId,
            string? query,
            ContractStatus? status,
            CancellationToken cancel)
        {
            IEnumerable<Contract> q = _contracts.Where(c => c.TenantId == tenantId);

            if (status.HasValue)
            {
                q = q.Where(c => c.Status == status.Value);
            }

            if (!string.IsNullOrWhiteSpace(query))
            {
                string term = query.Trim();
                q = q.Where(c =>
                    c.Title.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    c.Code.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    c.Signers.Any(s =>
                        s.FullName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                        s.Email.Contains(term, StringComparison.OrdinalIgnoreCase)));
            }

            return Task.FromResult<IReadOnlyList<Contract>>(q.OrderByDescending(c => c.CreatedAt).ToList());
        }

        public Task<Contract?> FindByIdAsync(Guid tenantId, Guid contractId, CancellationToken cancel) =>
            Task.FromResult(_contracts.FirstOrDefault(c => c.Id == contractId && c.TenantId == tenantId));

        Task<Contract?> IContractRepository.FindByIdAsync(Guid contractId, CancellationToken cancel) =>
            Task.FromResult(_contracts.FirstOrDefault(c => c.Id == contractId));

        public Task<Contract?> FindByCodeAsync(Guid tenantId, string code, CancellationToken cancel) =>
            Task.FromResult(_contracts.FirstOrDefault(c => c.TenantId == tenantId && string.Equals(c.Code, code, StringComparison.OrdinalIgnoreCase)));

        public Task<Contract?> FindBySignedFileHashAsync(string sha256Hex, CancellationToken cancel) =>
            Task.FromResult(_contracts.FirstOrDefault(c => c.HasSignedFile && c.CurrentFileHash == sha256Hex));

        public Task<bool> CodeExistsAsync(string code, CancellationToken cancel) =>
            Task.FromResult(_contracts.Any(c => string.Equals(c.Code, code, StringComparison.OrdinalIgnoreCase)));

        public Task AddAsync(Contract contract, CancellationToken cancel)
        {
            _contracts.Add(contract);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<Contract>> ExpireDueAsync(DateTimeOffset now, CancellationToken cancel) =>
            Task.FromResult<IReadOnlyList<Contract>>(_contracts.Where(c => c.MarkExpiredIfDue(now)).ToList());

        public Task<IReadOnlyList<Contract>> ListDueReminderCandidatesAsync(DateTimeOffset now, DateTimeOffset until, CancellationToken cancel) =>
            Task.FromResult<IReadOnlyList<Contract>>(_contracts
                .Where(c => c.Status is ContractStatus.Pending or ContractStatus.Signing && c.DueReminderSentAt is null && c.DueAt > now && c.DueAt <= until)
                .ToList());

        public Task ReplaceSignersAsync(Contract contract, IReadOnlyList<ContractSigner> newSigners, CancellationToken cancel) =>
            Task.CompletedTask;

        // IUserRepository
        Task<User?> IUserRepository.FindByIdAsync(Guid id, CancellationToken cancel) =>
            Task.FromResult(_users.FirstOrDefault(u => u.Id == id));

        public Task<IReadOnlyDictionary<Guid, User>> FindByIdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancel) =>
            Task.FromResult<IReadOnlyDictionary<Guid, User>>(_users.Where(u => ids.Contains(u.Id)).ToDictionary(u => u.Id));

        public Task<User?> FindByEmailAsync(string email, CancellationToken cancel) =>
            Task.FromResult(_users.FirstOrDefault(u => u.Email == User.NormalizeEmail(email)));

        public Task AddAsync(User user, CancellationToken cancel)
        {
            _users.Add(user);
            return Task.CompletedTask;
        }

        public Task SaveChangesAsync(CancellationToken cancel) => Task.CompletedTask;
    }
}
