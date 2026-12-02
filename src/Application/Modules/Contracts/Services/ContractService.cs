using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TrustSign.Application.Modules.Audit;
using TrustSign.Application.Modules.Identity;
using TrustSign.Application.Modules.Media;
using TrustSign.Application.Modules.Notifications;
using TrustSign.Application.Modules.Pki;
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

namespace TrustSign.Application.Modules.Contracts;

internal sealed class ContractService(
    IContractRepository contracts,
    IContractTemplateRepository templates,
    IUserRepository users,
    ITenantRepository tenantMembers,
    IIdentityVerifiedChecker identityChecker,
    ITenantVerifiedChecker tenantChecker,
    IMediaStorage fileStorage,
    IMediaSigner mediaSigner,
    IContractPdfGenerator pdfGenerator,
    IQuotaService quotaService,
    IUnitOfWork unitOfWork,
    IEmailSender emailSender,
    IAuditLogger audit,
    IOptions<SmtpOptions> smtpOptions,
    ISigningCertificateProvider certificates,
    IPdfSignatureVerifier signatureVerifier,
    TimeProvider timeProvider,
    ILogger<ContractService> logger) : IContractService
{
    private const string PngDataUrlPrefix = "data:image/png;base64,";
    private const int MaxSignatureBytes = 512 * 1024;

    // Nhật ký hash-chain của hợp đồng (F11, AUD-01): mỗi hợp đồng là một chuỗi riêng.
    internal const string AuditResourceType = "Contract";
    private static readonly Dictionary<string, string> AuditTitles = new()
    {
        ["contract.created"] = "Khởi tạo hợp đồng nháp",
        ["contract.submitted"] = "Trình duyệt hợp đồng",
        ["contract.returned"] = "Trả lại hợp đồng",
        ["contract.sent"] = "Gửi hợp đồng đi ký",
        ["contract.signed"] = "Ký hợp đồng",
        ["contract.approved"] = "Duyệt hợp đồng",
        ["contract.coordinated"] = "Điều phối người ký",
        ["contract.completed"] = "Hoàn tất hợp đồng",
        ["contract.declined"] = "Từ chối ký",
        ["contract.cancelled"] = "Hủy hợp đồng",
    };

    private sealed record ContractAuditPayload(string Detail, string FileHash);
    private readonly SmtpOptions _smtpOptions = smtpOptions.Value;

    public async Task<Result<IReadOnlyList<ContractListItemDto>>> ListAsync(
        Guid tenantId,
        Guid actorUserId,
        TenantRole actorRole,
        string? query,
        string? status,
        CancellationToken cancel = default)
    {
        ContractStatus? statusFilter = null;
        if (!string.IsNullOrWhiteSpace(status) &&
            Enum.TryParse(status.Trim(), ignoreCase: true, out ContractStatus parsed))
        {
            statusFilter = parsed;
        }

        // Nhân viên (Member) chỉ thấy hợp đồng mình tạo; Quản lý hợp đồng & Chủ DN thấy toàn bộ DN (TC20).
        Guid? creatorFilter = actorRole == TenantRole.Employee ? actorUserId : null;

        IReadOnlyList<Contract> list = await contracts.ListByTenantAsync(
            tenantId,
            creatorFilter,
            query,
            statusFilter,
            cancel);

        return list.Select(ToListItemDto).ToList();
    }

    public async Task<Result<ContractDetailDto>> GetByIdAsync(
        Guid tenantId,
        Guid actorUserId,
        TenantRole actorRole,
        Guid contractId,
        CancellationToken cancel = default)
    {
        Result<Contract> accessResult = await GetAuthorizedContractAsync(tenantId, actorUserId, actorRole, contractId, cancel);
        if (accessResult.IsFailure)
        {
            return accessResult.Error;
        }

        Contract contract = accessResult.Value;
        DateTimeOffset now = timeProvider.GetUtcNow();
        string documentUrl = mediaSigner.CreateDocumentUrl(tenantId, contract.Id, now);

        IReadOnlyList<ContractSignerDto> signerDtos = contract.Signers
            .OrderBy(s => s.SignOrder)
            .Select(s => new ContractSignerDto(
                s.SignOrder,
                s.FullName,
                s.Email,
                s.Status.ToString(),
                s.SignedAt,
                s.DeclineReason,
                s.PageNumber,
                s.BoxX,
                s.BoxY,
                s.BoxWidth,
                s.BoxHeight,
                s.Role.ToString(),
                s.Phone,
                s.Organization,
                s.Title))
            .ToList();

        ContractListItemDto summary = ToListItemDto(contract);
        IReadOnlyList<ContractEventDto> events = (await audit.ListForResourceAsync(
                tenantId, AuditResourceType, contract.Id.ToString(), cancel))
            .Select(ToEventDto)
            .ToList();

        return new ContractDetailDto(
            summary.Id,
            summary.Code,
            summary.Title,
            summary.Partner,
            summary.CreatorName,
            summary.Status,
            summary.SentAt,
            summary.DueAt,
            summary.CurrentSigner,
            signerDtos,
            await ReadSignaturesAsync(contract, cancel),
            events,
            documentUrl);
    }

    public async Task<Result<CreatedContractResponseDto>> CreateFromTemplateAsync(
        Guid tenantId,
        Guid userId,
        CreateFromTemplateRequestDto request,
        CancellationToken cancel = default)
    {
        if (!await identityChecker.IsVerifiedAsync(userId, cancel))
        {
            return IdentityErrors.IdentityNotVerified;
        }

        string trimmedTitle = request.Title?.Trim() ?? string.Empty;
        if (trimmedTitle.Length is 0 or > 200)
        {
            return ContractErrors.InvalidContractTitle;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        bool oneOff = !string.IsNullOrWhiteSpace(request.Content);
        ContractTemplate? template;
        if (oneOff)
        {
            // Mẫu tạm chỉ để tách biến và điền giá trị, không lưu: nhân viên không có quyền thêm mẫu cho doanh nghiệp.
            Result<ContractTemplate> temporary = ContractTemplate.Create(
                tenantId, trimmedTitle, request.Content!, userId, string.Empty, now);
            if (temporary.IsFailure)
            {
                return temporary.Error;
            }

            template = temporary.Value;
        }
        else
        {
            template = await templates.FindByIdAsync(tenantId, request.TemplateId ?? Guid.Empty, cancel);
        }

        if (template is null)
        {
            return ContractErrors.TemplateNotFound;
        }

        Result<string> renderResult = template.Render(request.Values);
        if (renderResult.IsFailure)
        {
            return renderResult.Error;
        }

        string code = await GenerateUniqueContractCodeAsync(now, cancel);

        byte[] pdfBytes = pdfGenerator.RenderTemplateToPdf(
            trimmedTitle,
            code,
            renderResult.Value,
            now);

        return await PersistDraftAsync(
            tenantId,
            userId,
            trimmedTitle,
            oneOff ? null : template.Id,
            code,
            pdfBytes,
            request.Signers,
            now,
            cancel);
    }

    public async Task<Result<CreatedContractResponseDto>> UploadDraftAsync(
        Guid tenantId,
        Guid userId,
        string title,
        ReadOnlyMemory<byte> pdfBytes,
        IReadOnlyList<SetSignerItemDto>? signers,
        CancellationToken cancel = default)
    {
        if (!await identityChecker.IsVerifiedAsync(userId, cancel))
        {
            return IdentityErrors.IdentityNotVerified;
        }

        string trimmedTitle = title?.Trim() ?? string.Empty;
        if (trimmedTitle.Length is 0 or > 200)
        {
            return ContractErrors.InvalidContractTitle;
        }

        Result check = await CheckUploadAsync(pdfBytes, cancel);
        if (check.IsFailure)
        {
            return check.Error;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        string code = await GenerateUniqueContractCodeAsync(now, cancel);

        return await PersistDraftAsync(
            tenantId,
            userId,
            trimmedTitle,
            templateId: null,
            code,
            pdfBytes,
            signers,
            now,
            cancel);
    }

    public async Task<Result> CheckUploadAsync(ReadOnlyMemory<byte> pdfBytes, CancellationToken cancel = default)
    {
        if (pdfBytes.IsEmpty || !IsValidPdf(pdfBytes.Span))
        {
            return ContractErrors.InvalidPdfFile;
        }

        // Ký tiếp lên file đã có chữ ký số làm hỏng xác minh (báo bị sửa, nhận nhầm hợp đồng cũ) hoặc trùng tên ô ký.
        // shortcut: file có chữ ký mà bộ kiểm không đọc được thì trả danh sách rỗng nên vẫn lọt; chặn cả file không đọc được khi cần.
        IReadOnlyList<PdfSignatureInfo> signatures = await signatureVerifier.InspectAsync(pdfBytes.ToArray(), cancel);
        if (signatures.Count == 0)
        {
            return Result.Success();
        }

        // Phải nối về Root CA mới tin là của hệ thống: chứng thư giả chép được số serial.
        return signatures.Any(s => s.TrustedChain && s.ContractId is not null)
            ? ContractErrors.PdfSignedBySystem
            : ContractErrors.PdfAlreadySigned;
    }

    public async Task<Result> SetSignersAsync(
        Guid tenantId,
        Guid actorUserId,
        TenantRole actorRole,
        Guid contractId,
        SetSignersRequestDto request,
        CancellationToken cancel = default)
    {
        Result<Contract> accessResult = await GetAuthorizedContractAsync(tenantId, actorUserId, actorRole, contractId, cancel);
        if (accessResult.IsFailure)
        {
            return accessResult.Error;
        }

        Contract contract = accessResult.Value;
        DateTimeOffset now = timeProvider.GetUtcNow();
        Result setResult = contract.SetSigners(ToSpecs(request.Signers), now);
        if (setResult.IsFailure)
        {
            return setResult.Error;
        }

        await contracts.ReplaceSignersAsync(contract, contract.Signers, cancel);
        return Result.Success();
    }

    public async Task<Result> SendForSigningAsync(
        Guid tenantId,
        Guid actorUserId,
        TenantRole actorRole,
        Guid contractId,
        SendContractRequestDto request,
        CancellationToken cancel = default)
    {
        Result<Contract> accessResult = await GetAuthorizedContractAsync(tenantId, actorUserId, actorRole, contractId, cancel);
        if (accessResult.IsFailure)
        {
            return accessResult.Error;
        }

        if (actorRole == TenantRole.Employee)
        {
            return ContractErrors.ApprovalRequired;
        }

        // Người ký chỉ nên nhận lời mời từ doanh nghiệp đã được xác thực pháp nhân; bản nháp thì doanh nghiệp nào cũng soạn được.
        if (!await tenantChecker.IsVerifiedAsync(tenantId, cancel))
        {
            return TenantVerificationErrors.TenantNotVerified;
        }

        Contract contract = accessResult.Value;
        DateTimeOffset now = timeProvider.GetUtcNow();

        // Gửi một hợp đồng đang chờ duyệt chính là duyệt nó: nhật ký ghi tên người duyệt.
        string approval = contract.Status == ContractStatus.PendingApproval
            ? $"{(await users.FindByIdAsync(actorUserId, cancel))?.FullName ?? "Thành viên"} đã duyệt. "
            : string.Empty;

        // Nếu hết hạn mức hoặc thuê bao hết hạn, transaction rollback để hợp đồng giữ nguyên trạng thái.
        Result txResult = await unitOfWork.ExecuteInTransactionAsync(async () =>
        {
            Result markSent = contract.MarkSent(request.DueAt, now);
            if (markSent.IsFailure)
            {
                return markSent.Error;
            }

            Result quota = await quotaService.ConsumeQuotaAsync(tenantId, cancel);
            if (quota.IsFailure)
            {
                return quota.Error;
            }

            ContractSigner? first = contract.Signers.FirstOrDefault(s => s.Status == SignerStatus.Current);
            await LogContractAsync(
                contract,
                actorUserId,
                "contract.sent",
                approval + (first is null
                    ? "Đã khóa nội dung hợp đồng"
                    : $"Đã khóa nội dung và gửi lượt #{first.SignOrder} tới {first.FullName} ({first.Email})"),
                cancel);
            await contracts.SaveChangesAsync(cancel);
            return Result.Success();
        }, cancel);

        if (txResult.IsFailure)
        {
            return txResult.Error;
        }

        // Gửi email thông báo cho người ký/duyệt đầu tiên (bỏ qua Cc)
        ContractSigner? firstSigner = contract.Signers
            .Where(s => s.Role != RecipientRole.Cc)
            .OrderBy(s => s.SignOrder)
            .FirstOrDefault();

        if (firstSigner is not null)
        {
            await TrySendFirstSignerNotificationAsync(contract, firstSigner, cancel);
        }

        return Result.Success();
    }

    public async Task<Result> SubmitForApprovalAsync(
        Guid tenantId,
        Guid actorUserId,
        TenantRole actorRole,
        Guid contractId,
        CancellationToken cancel = default)
    {
        Result<Contract> accessResult = await GetAuthorizedContractAsync(tenantId, actorUserId, actorRole, contractId, cancel);
        if (accessResult.IsFailure)
        {
            return accessResult.Error;
        }

        Contract contract = accessResult.Value;
        Result submitted = contract.SubmitForApproval();
        if (submitted.IsFailure)
        {
            return submitted.Error;
        }

        await LogContractAsync(contract, actorUserId, "contract.submitted", $"{contract.CreatorName} chờ duyệt để gửi ký.", cancel);
        await contracts.SaveChangesAsync(cancel);
        await NotifyApproversAsync(contract, actorUserId, cancel);
        return Result.Success();
    }

    public async Task<Result> ReturnForRevisionAsync(
        Guid tenantId,
        Guid actorUserId,
        TenantRole actorRole,
        Guid contractId,
        string reason,
        CancellationToken cancel = default)
    {
        if (actorRole == TenantRole.Employee)
        {
            return IdentityErrors.TenantAccessDenied;
        }

        string trimmedReason = reason?.Trim() ?? string.Empty;
        if (trimmedReason.Length is 0 or > 500)
        {
            return ContractErrors.InvalidReturnReason;
        }

        Result<Contract> accessResult = await GetAuthorizedContractAsync(tenantId, actorUserId, actorRole, contractId, cancel);
        if (accessResult.IsFailure)
        {
            return accessResult.Error;
        }

        Contract contract = accessResult.Value;
        Result returned = contract.ReturnToDraft();
        if (returned.IsFailure)
        {
            return returned.Error;
        }

        string reviewer = (await users.FindByIdAsync(actorUserId, cancel))?.FullName ?? "Thành viên";
        await LogContractAsync(contract, actorUserId, "contract.returned", $"{reviewer} trả lại. Lý do: {trimmedReason}", cancel);
        await contracts.SaveChangesAsync(cancel);

        if (await users.FindByIdAsync(contract.CreatedByUserId, cancel) is { } creator)
        {
            await TrySendApprovalEmailAsync(
                contract,
                creator,
                "Hợp đồng bị trả lại",
                $"{reviewer} đã trả lại hợp đồng với lý do: <strong>{WebUtility.HtmlEncode(trimmedReason)}</strong><br/>Bạn sửa được người nhận và ô ký rồi trình lại. Nếu sai nội dung, hãy hủy và soạn bản mới.",
                cancel);
        }

        return Result.Success();
    }

    private async Task NotifyApproversAsync(Contract contract, Guid submitterId, CancellationToken cancel)
    {
        Guid[] approverIds = (await tenantMembers.GetMembersAsync(contract.TenantId, cancel))
            .Where(m => m.Role != TenantRole.Employee && m.UserId != submitterId)
            .Select(m => m.UserId)
            .ToArray();

        foreach (User approver in (await users.FindByIdsAsync(approverIds, cancel)).Values)
        {
            await TrySendApprovalEmailAsync(
                contract,
                approver,
                "Hợp đồng chờ duyệt",
                $"{WebUtility.HtmlEncode(contract.CreatorName)} vừa trình một hợp đồng, cần bạn duyệt trước khi gửi ký.",
                cancel);
        }
    }

    /// <summary>Email nội bộ (duyệt, tiến độ ký, hết hạn) có nút vào hệ thống; gửi lỗi chỉ ghi log để không chặn thao tác đã lưu.</summary>
    private async Task TrySendApprovalEmailAsync(
        Contract contract,
        User recipient,
        string heading,
        string bodyHtml,
        CancellationToken cancel)
    {
        try
        {
            string viewUrl = $"{_smtpOptions.FrontendBaseUrl.TrimEnd('/')}/app/contracts/{contract.Id}";
            string html = $"""
                <div style="font-family:'Segoe UI',Roboto,Arial,sans-serif;max-width:560px;margin:0 auto;color:#1f2328;line-height:1.6;">
                  <h2 style="color:#1b3a5c;margin-bottom:12px;">{heading}</h2>
                  <p>Xin chào <strong>{WebUtility.HtmlEncode(recipient.FullName)}</strong>,</p>
                  <p>Hợp đồng <strong>{WebUtility.HtmlEncode(contract.Title)}</strong> (Mã: <code>{contract.Code}</code>)</p>
                  <p>{bodyHtml}</p>
                  <p style="margin:24px 0;"><a href="{viewUrl}" style="background:#1b3a5c;color:#ffffff;text-decoration:none;padding:10px 20px;border-radius:4px;display:inline-block;font-weight:600;">Xem trong hệ thống</a></p>
                </div>
                """;

            await emailSender.SendAsync(
                new EmailMessage(recipient.Email, $"[Chữ Tín] {heading}: {contract.Code} - {contract.Title}", html),
                cancel);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Không gửi được email nội bộ hợp đồng {ContractCode} tới {Email}", contract.Code, recipient.Email);
        }
    }

    public async Task<Result> CancelAsync(
        Guid tenantId,
        Guid actorUserId,
        TenantRole actorRole,
        Guid contractId,
        CancellationToken cancel = default)
    {
        Result<Contract> accessResult = await GetAuthorizedContractAsync(tenantId, actorUserId, actorRole, contractId, cancel);
        if (accessResult.IsFailure)
        {
            return accessResult.Error;
        }

        Contract contract = accessResult.Value;
        DateTimeOffset now = timeProvider.GetUtcNow();
        Result cancelResult = contract.Cancel(now);
        if (cancelResult.IsFailure)
        {
            return cancelResult.Error;
        }

        await LogContractAsync(contract, actorUserId, "contract.cancelled", "Hợp đồng đã bị hủy và dừng luồng ký.", cancel);
        await contracts.SaveChangesAsync(cancel);
        return Result.Success();
    }

    public async Task<Result<byte[]>> GetDocumentBytesByTokenAsync(
        Guid contractId,
        string token,
        CancellationToken cancel = default)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        if (!mediaSigner.TryValidateDocumentToken(token, now, out Guid tokenTenantId, out Guid tokenContractId) ||
            tokenContractId != contractId)
        {
            return ContractErrors.DocumentAccessDenied;
        }

        Contract? contract = await contracts.FindByIdAsync(tokenTenantId, contractId, cancel);
        if (contract is null)
        {
            return ContractErrors.ContractNotFound;
        }

        // Có người đã ký thì trả bản đã đóng chữ ký, để người ký sau và người xem thấy chữ ký của các lượt trước.
        byte[]? bytes = await fileStorage.ReadAsync(contract.HasSignedFile ? contract.SignedStorageKey : contract.StorageKey, cancel);
        if (bytes is null)
        {
            return ContractErrors.ContractNotFound;
        }

        return bytes;
    }

    /// <summary>
    /// Nối chữ ký PAdES của người vừa ký vào bản PDF của lượt trước, lưu thành revision riêng và thành signed.pdf,
    /// rồi ghi mã băm mới vào hợp đồng. Ký lại sau lỗi đọc lại đúng revision trước nên chỉ ghi đè revision này,
    /// không thêm chữ ký thứ hai cho cùng một người (TC07).
    /// </summary>
    private async Task<Result> WriteSignedPdfAsync(
        Contract contract,
        ContractSigner current,
        byte[]? currentPng,
        DateTimeOffset now,
        CancellationToken cancel)
    {
        // Người duyệt không ký số: file giữ nguyên, lượt duyệt đã nằm trong nhật ký hash-chain.
        if (current.Role != RecipientRole.Signer)
        {
            return Result.Success();
        }

        List<ContractSigner> signedBefore = contract.Signers
            .Where(s => s.Role == RecipientRole.Signer && s.Status == SignerStatus.Signed && s.Id != current.Id)
            .ToList();
        int revision = signedBefore.Count + 1;
        int slot = signedBefore.Count(s => s.BoxWidth > 0 && s.BoxHeight > 0);

        byte[]? previous = revision > 1
            ? await fileStorage.ReadAsync(contract.SignedRevisionKey(revision - 1), cancel)
            : null;
        if (previous is null)
        {
            byte[]? original = await fileStorage.ReadAsync(contract.StorageKey, cancel);
            if (original is null)
            {
                return ContractErrors.ContractNotFound;
            }

            previous = pdfGenerator.PrepareForSigning(original);
        }

        byte[] output;
        try
        {
            SigningCredential credential = await certificates.IssueAsync(
                new SignerSubject(current.FullName, current.Email, current.Organization, contract.TenantId, contract.Id, current.Id),
                cancel);
            SignatureStamp stamp = new(
                current.PageNumber,
                current.BoxX,
                current.BoxY,
                current.BoxWidth,
                current.BoxHeight,
                current.FullName,
                current.SignedAt ?? now,
                currentPng);
            output = pdfGenerator.SignPades(
                previous,
                new PadesSignRequest(stamp, slot, $"Signature{current.SignOrder}", credential, $"Ký hợp đồng {contract.Code}"));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Không ký số được PDF của hợp đồng {ContractCode}", contract.Code);
            return ContractErrors.SignedPdfFailed;
        }

        await fileStorage.SaveAsync(contract.SignedRevisionKey(revision), output, cancel);
        await fileStorage.SaveAsync(contract.SignedStorageKey, output, cancel);
        contract.RecordSignedFile(Convert.ToHexStringLower(SHA256.HashData(output)));
        return Result.Success();
    }

    /// <summary>Chữ ký PAdES đọc từ bản đã ký hiện hành (F10, F12); chưa ai ký thì rỗng.</summary>
    private async Task<IReadOnlyList<ContractSignatureDto>> ReadSignaturesAsync(Contract contract, CancellationToken cancel)
    {
        if (!contract.HasSignedFile || await fileStorage.ReadAsync(contract.SignedStorageKey, cancel) is not { } signed)
        {
            return [];
        }

        return (await signatureVerifier.InspectAsync(signed, cancel))
            .Select(s => new ContractSignatureDto(s.SignerName, s.SignerEmail ?? string.Empty, s.Issuer, s.SerialNumber, s.SignedAt, null, s.Valid))
            .ToList();
    }

    public async Task<Result> ProcessSignOrApproveAsync(
        Guid contractId,
        Guid signerId,
        string? signaturePng,
        bool agreed,
        CancellationToken cancel = default)
    {
        // Bày tỏ ý chí rõ ràng trước khi ghi nhận chữ ký: người ký phải đánh dấu đã đọc và đồng ý.
        if (!agreed)
        {
            return SigningErrors.ConsentRequired;
        }

        Contract? contract = await contracts.FindByIdAsync(contractId, cancel);
        if (contract is null)
        {
            return ContractErrors.ContractNotFound;
        }

        ContractSigner? signer = contract.Signers.FirstOrDefault(s => s.Id == signerId);
        if (signer is null)
        {
            return ContractErrors.SignerNotFound;
        }

        // Bấm ký lần hai (hoặc gửi lại khi mất phản hồi) trả thành công mà không ghi thêm chữ ký (TC07).
        if (signer.Status == SignerStatus.Signed)
        {
            return Result.Success();
        }

        byte[]? signatureBytes = null;
        string? signatureKey = null;
        if (signer.Role == RecipientRole.Signer)
        {
            signatureBytes = DecodeSignaturePng(signaturePng);
            // Phải đọc được thành ảnh thật: đóng chữ ký lên PDF sau này sẽ hỏng nếu chỉ đúng vài byte đầu của PNG.
            if (signatureBytes is null || !pdfGenerator.IsDecodableImage(signatureBytes))
            {
                return SigningErrors.SignatureImageInvalid;
            }

            signatureKey = $"tenants/{contract.TenantId:D}/contracts/{contract.Id:D}/signatures/{signer.Id:D}.png";
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        Result advance = contract.SignOrApproveCurrent(signerId, now, signatureKey);
        if (advance.IsFailure)
        {
            return advance.Error;
        }

        if (signatureBytes is not null)
        {
            await fileStorage.SaveAsync(signatureKey!, signatureBytes, cancel);
        }

        // Dựng bản PDF mang chữ ký trước khi ghi nhật ký để mã băm hiện hành đi vào chuỗi băm của lượt ký này.
        Result written = await WriteSignedPdfAsync(contract, signer, signatureBytes, now, cancel);
        if (written.IsFailure)
        {
            return written.Error;
        }

        bool isApprover = signer.Role == RecipientRole.Approver;
        await LogContractAsync(
            contract,
            null,
            isApprover ? "contract.approved" : "contract.signed",
            $"Lượt #{signer.SignOrder}: {signer.FullName} ({signer.Email}) xác nhận đã đọc toàn bộ hợp đồng, đồng ý và đã {(isApprover ? "duyệt" : "ký")}",
            cancel);

        if (contract.Status == ContractStatus.Completed)
        {
            await LogContractAsync(contract, null, "contract.completed", "Tất cả người ký và duyệt đã hoàn thành lượt của mình.", cancel);
        }

        // Lưu trước rồi mới gửi email: lưu lỗi thì không ai nhận thư mời cho một lượt chưa được ghi nhận.
        await contracts.SaveChangesAsync(cancel);

        if (contract.Status == ContractStatus.Completed)
        {
            await NotifyCompletedAsync(contract, cancel);
        }
        else if (contract.Signers.FirstOrDefault(s => s.Status == SignerStatus.Current) is { } next)
        {
            await TrySendFirstSignerNotificationAsync(contract, next, cancel);
            await NotifyCreatorProgressAsync(contract, signer, next, cancel);
        }

        return Result.Success();
    }

    /// <summary>Người tạo (người quản lý hợp đồng) được báo từng lượt xong; bỏ qua khi chính họ vừa ký.</summary>
    private async Task NotifyCreatorProgressAsync(Contract contract, ContractSigner done, ContractSigner next, CancellationToken cancel)
    {
        if (await users.FindByIdAsync(contract.CreatedByUserId, cancel) is not { } creator ||
            string.Equals(creator.Email, done.Email, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        string action = done.Role == RecipientRole.Approver ? "duyệt" : "ký";
        await TrySendApprovalEmailAsync(
            contract,
            creator,
            $"Đã {action} lượt #{done.SignOrder}",
            $"<strong>{WebUtility.HtmlEncode(done.FullName)}</strong> ({WebUtility.HtmlEncode(done.Email)}) đã {action} lúc {VietnamTime.Format(done.SignedAt ?? timeProvider.GetUtcNow())}.<br/>" +
            $"Lượt tiếp theo: #{next.SignOrder} <strong>{WebUtility.HtmlEncode(next.FullName)}</strong> ({WebUtility.HtmlEncode(next.Email)}, {RoleLabel(next.Role)}). Hệ thống đã gửi email mời cho người này.",
            cancel);
    }

    public async Task<int> ExpireDueAsync(CancellationToken cancel = default)
    {
        IReadOnlyList<Contract> expired = await contracts.ExpireDueAsync(timeProvider.GetUtcNow(), cancel);
        if (expired.Count == 0)
        {
            return 0;
        }

        IReadOnlyDictionary<Guid, User> creators = await users.FindByIdsAsync(expired.Select(c => c.CreatedByUserId).Distinct().ToArray(), cancel);
        foreach (Contract contract in expired)
        {
            if (creators.TryGetValue(contract.CreatedByUserId, out User? creator))
            {
                await TrySendApprovalEmailAsync(
                    contract,
                    creator,
                    "Hợp đồng đã hết hạn ký",
                    $"Đã quá hạn ký ({VietnamTime.Format(contract.DueAt!.Value)}) mà các bên chưa ký đủ, nên hợp đồng đã đóng lại và không ký tiếp được. Nếu vẫn cần, hãy soạn và gửi lại bản mới.",
                    cancel);
            }
        }

        return expired.Count;
    }

    public async Task<Result> CoordinateAsync(
        Guid contractId,
        Guid signerId,
        IReadOnlyList<SetSignerItemDto> recipients,
        CancellationToken cancel = default)
    {
        Contract? contract = await contracts.FindByIdAsync(contractId, cancel);
        if (contract is null)
        {
            return ContractErrors.ContractNotFound;
        }

        ContractSigner? coordinator = contract.Signers.FirstOrDefault(s => s.Id == signerId);
        if (coordinator is null)
        {
            return ContractErrors.SignerNotFound;
        }

        // Gửi lại sau khi đã điều phối (mất phản hồi) trả thành công, không chèn người lần hai.
        if (coordinator.Role == RecipientRole.Coordinator && coordinator.Status == SignerStatus.Signed)
        {
            return Result.Success();
        }

        // Giữ đúng thứ tự người điều phối nhập, không sắp theo Order client gửi.
        List<ContractSignerSpec> specs = (recipients ?? [])
            .Select(s => new ContractSignerSpec(s.FullName, s.Email, Role: s.Role, Phone: s.Phone, Organization: s.Organization, Title: s.Title))
            .ToList();

        DateTimeOffset now = timeProvider.GetUtcNow();
        Result coordinated = contract.Coordinate(signerId, specs, now);
        if (coordinated.IsFailure)
        {
            return coordinated.Error;
        }

        string addedList = string.Join(", ", contract.Signers
            .Where(s => s.SignOrder > coordinator.SignOrder && s.SignOrder <= coordinator.SignOrder + specs.Count)
            .OrderBy(s => s.SignOrder)
            .Select(s => $"#{s.SignOrder} {s.FullName} ({s.Email}, {RoleLabel(s.Role)})"));
        await LogContractAsync(
            contract,
            null,
            "contract.coordinated",
            $"Lượt #{coordinator.SignOrder}: {coordinator.FullName} ({coordinator.Email}) đã điều phối: {addedList}",
            cancel);

        await contracts.SaveChangesAsync(cancel);

        if (contract.Signers.FirstOrDefault(s => s.Status == SignerStatus.Current) is { } next)
        {
            await TrySendFirstSignerNotificationAsync(contract, next, cancel);
        }

        return Result.Success();
    }

    private static string RoleLabel(RecipientRole role) => role switch
    {
        RecipientRole.Approver => "duyệt",
        RecipientRole.Cc => "nhận bản sao",
        RecipientRole.Coordinator => "điều phối",
        _ => "ký",
    };

    public async Task<Result> DeclineAsync(
        Guid contractId,
        Guid signerId,
        string reason,
        CancellationToken cancel = default)
    {
        Contract? contract = await contracts.FindByIdAsync(contractId, cancel);
        if (contract is null)
        {
            return ContractErrors.ContractNotFound;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        Result decline = contract.DeclineCurrent(signerId, reason, now);
        if (decline.IsFailure)
        {
            return decline.Error;
        }

        ContractSigner signer = contract.Signers.First(s => s.Id == signerId);
        await LogContractAsync(
            contract,
            null,
            "contract.declined",
            $"Lượt #{signer.SignOrder}: {signer.FullName} ({signer.Email}) từ chối. Lý do: {signer.DeclineReason}",
            cancel);
        await contracts.SaveChangesAsync(cancel);

        await NotifyCreatorDeclinedAsync(contract, signer, cancel);
        return Result.Success();
    }

    private async Task<Result<Contract>> GetAuthorizedContractAsync(
        Guid tenantId,
        Guid actorUserId,
        TenantRole actorRole,
        Guid contractId,
        CancellationToken cancel)
    {
        Contract? contract = await contracts.FindByIdAsync(tenantId, contractId, cancel);
        if (contract is null)
        {
            return ContractErrors.ContractNotFound;
        }

        if (actorRole == TenantRole.Employee && contract.CreatedByUserId != actorUserId)
        {
            return IdentityErrors.TenantAccessDenied;
        }

        return contract;
    }

    private static List<ContractSignerSpec> ToSpecs(IReadOnlyList<SetSignerItemDto>? items) =>
        (items ?? [])
            .OrderBy(s => s.Order ?? int.MaxValue)
            .Select(s => new ContractSignerSpec(
                s.FullName,
                s.Email,
                s.PageNumber,
                s.BoxX,
                s.BoxY,
                s.BoxWidth,
                s.BoxHeight,
                s.Role,
                s.Phone,
                s.Organization,
                s.Title))
            .ToList();

    private async Task<Result<CreatedContractResponseDto>> PersistDraftAsync(
        Guid tenantId,
        Guid userId,
        string title,
        Guid? templateId,
        string code,
        ReadOnlyMemory<byte> pdfBytes,
        IReadOnlyList<SetSignerItemDto>? signers,
        DateTimeOffset now,
        CancellationToken cancel)
    {
        Guid contractId = Guid.CreateVersion7(now);
        string sha256Hex = Convert.ToHexStringLower(SHA256.HashData(pdfBytes.Span));
        string storageKey = $"tenants/{tenantId:D}/contracts/{contractId:D}/original.pdf";

        User? creator = await users.FindByIdAsync(userId, cancel);
        string creatorName = creator?.FullName ?? "Thành viên";

        Result<Contract> draftResult = Contract.CreateDraft(
            contractId,
            tenantId,
            code,
            title,
            templateId,
            storageKey,
            sha256Hex,
            pdfBytes.Length,
            userId,
            creatorName,
            now);

        if (draftResult.IsFailure)
        {
            return draftResult.Error;
        }

        // Kiểm người nhận trước khi lưu file và ghi DB: sai thì không để lại bản nháp dở dang.
        if (signers is not null)
        {
            Result setSigners = draftResult.Value.SetSigners(ToSpecs(signers), now);
            if (setSigners.IsFailure)
            {
                return setSigners.Error;
            }
        }

        await fileStorage.SaveAsync(storageKey, pdfBytes, cancel);
        await contracts.AddAsync(draftResult.Value, cancel);
        await LogContractAsync(draftResult.Value, userId, "contract.created", $"Người tạo: {creatorName}", cancel);

        return new CreatedContractResponseDto(contractId);
    }

    public async Task<Result> RemindCurrentSignerAsync(
        Guid tenantId,
        Guid actorUserId,
        TenantRole actorRole,
        Guid contractId,
        CancellationToken cancel = default)
    {
        Result<Contract> accessResult = await GetAuthorizedContractAsync(tenantId, actorUserId, actorRole, contractId, cancel);
        if (accessResult.IsFailure)
        {
            return accessResult.Error;
        }

        ContractSigner? current = accessResult.Value.Signers.FirstOrDefault(s => s.Status == SignerStatus.Current);
        if (current is null)
        {
            return ContractErrors.NoPendingSigner;
        }

        return await TrySendFirstSignerNotificationAsync(accessResult.Value, current, cancel)
            ? Result.Success()
            : ContractErrors.InvitationEmailFailed;
    }

    /// <summary>Gửi email mời ký/duyệt; trả false nếu gửi lỗi (đã ghi log) để luồng ký không bị chặn.</summary>
    private async Task<bool> TrySendFirstSignerNotificationAsync(
        Contract contract,
        ContractSigner firstSigner,
        CancellationToken cancel)
    {
        try
        {
            string baseUrl = _smtpOptions.FrontendBaseUrl.TrimEnd('/');
            string safeTitle = WebUtility.HtmlEncode(contract.Title);
            string safeSigner = WebUtility.HtmlEncode(firstSigner.FullName);
            string roleLabel = firstSigner.Role switch
            {
                RecipientRole.Approver => "duyệt",
                RecipientRole.Coordinator => "điều phối",
                _ => "ký",
            };
            string signingToken = mediaSigner.CreateSigningToken(contract.Id, firstSigner.Id, timeProvider.GetUtcNow());
            string signUrl = $"{baseUrl}/sign/{Uri.EscapeDataString(signingToken)}";

            string html = $"""
                <div style="font-family:'Segoe UI',Roboto,Arial,sans-serif;max-width:560px;margin:0 auto;color:#1f2328;line-height:1.6;">
                  <h2 style="color:#1b3a5c;margin-bottom:12px;">Yêu cầu {roleLabel} hợp đồng điện tử</h2>
                  <p>Xin chào <strong>{safeSigner}</strong>,</p>
                  <p>Bạn được mời {roleLabel} hợp đồng <strong>{safeTitle}</strong> (Mã: <code>{contract.Code}</code>) trên nền tảng Chữ Tín (TrustSign).</p>
                  <p>Hạn xử lý: <strong>{(contract.DueAt is { } dueAt ? VietnamTime.Format(dueAt) : "không giới hạn")}</strong></p>
                  <p style="margin:24px 0;">
                    <a href="{signUrl}" style="background:#1b3a5c;color:#ffffff;text-decoration:none;padding:12px 24px;border-radius:4px;display:inline-block;font-weight:600;">
                      Xem và {roleLabel} hợp đồng
                    </a>
                  </p>
                  <p style="font-size:13px;color:#5f6b7a;">Hoặc mở trực tiếp: <a href="{signUrl}">{signUrl}</a></p>
                  <p style="font-size:13px;color:#5f6b7a;">Mã băm SHA-256 gốc: <code>{contract.OriginalFileHash}</code></p>
                  <p style="font-size:12px;color:#5f6b7a;">Hệ thống hợp đồng điện tử Chữ Tín ({baseUrl}).</p>
                </div>
                """;

            await emailSender.SendAsync(
                new EmailMessage(firstSigner.Email, $"[Chữ Tín] Mời {roleLabel} hợp đồng {contract.Code} - {contract.Title}", html),
                cancel);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Không gửi được email mời ký/duyệt hợp đồng {ContractCode} tới {Email}", contract.Code, firstSigner.Email);
            return false;
        }
    }

    /// <summary>
    /// Hoàn tất thì gửi bản PDF đã ký đính kèm cho mọi bên (người ký, người duyệt, điều phối, Cc) và người khởi tạo: đối tác
    /// ở doanh nghiệp khác không có quyền vào hệ thống nên email là chỗ họ giữ bản đã ký. Mỗi địa chỉ nhận một thư.
    /// </summary>
    private async Task NotifyCompletedAsync(Contract contract, CancellationToken cancel)
    {
        byte[]? pdf = await fileStorage.ReadAsync(contract.HasSignedFile ? contract.SignedStorageKey : contract.StorageKey, cancel);
        EmailAttachment? attachment = pdf is null ? null : new EmailAttachment($"{contract.Code}-da-ky.pdf", pdf, "application/pdf");
        if (attachment is null)
        {
            logger.LogWarning("Không đọc được PDF của hợp đồng {ContractCode} để đính kèm email hoàn tất", contract.Code);
        }

        User? creator = await users.FindByIdAsync(contract.CreatedByUserId, cancel);
        List<(string Email, string Name, bool IsCreator)> recipients = [];
        if (creator is not null)
        {
            recipients.Add((creator.Email, creator.FullName, true));
        }

        recipients.AddRange(contract.Signers.OrderBy(s => s.SignOrder).Select(s => (s.Email, s.FullName, false)));

        string baseUrl = _smtpOptions.FrontendBaseUrl.TrimEnd('/');
        string viewUrl = $"{baseUrl}/app/contracts/{contract.Id}";
        string safeTitle = WebUtility.HtmlEncode(contract.Title);
        foreach ((string email, string name, bool isCreator) in recipients.DistinctBy(r => r.Email, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                string view = isCreator
                    ? $"""<p style="margin:24px 0;"><a href="{viewUrl}" style="background:#1b3a5c;color:#ffffff;text-decoration:none;padding:10px 20px;border-radius:4px;display:inline-block;font-weight:600;">Xem trong hệ thống</a></p>"""
                    : string.Empty;
                string html = $"""
                    <div style="font-family:'Segoe UI',Roboto,Arial,sans-serif;max-width:560px;margin:0 auto;color:#1f2328;line-height:1.6;">
                      <h2 style="color:#1b3a5c;margin-bottom:12px;">Hợp đồng điện tử đã hoàn tất</h2>
                      <p>Xin chào <strong>{WebUtility.HtmlEncode(name)}</strong>,</p>
                      <p>Hợp đồng <strong>{safeTitle}</strong> (Mã: <code>{contract.Code}</code>) đã được tất cả các bên ký hoàn tất. Bản PDF mang chữ ký được đính kèm email này, vui lòng lưu giữ.</p>
                      {view}
                      <p style="font-size:12px;color:#5f6b7a;">Mã băm SHA-256 của bản đính kèm: <code>{contract.CurrentFileHash}</code></p>
                      <p style="font-size:12px;color:#5f6b7a;">Hệ thống hợp đồng điện tử Chữ Tín ({baseUrl}).</p>
                    </div>
                    """;
                await emailSender.SendAsync(
                    new EmailMessage(email, $"[Chữ Tín] Hợp đồng đã hoàn tất: {contract.Code} - {contract.Title}", html, attachment),
                    cancel);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Không gửi được email hoàn tất tới {Email}", email);
            }
        }
    }

    private async Task<string> GenerateUniqueContractCodeAsync(DateTimeOffset now, CancellationToken cancel)
    {
        for (int i = 0; i < 10; i++)
        {
            int num = RandomNumberGenerator.GetInt32(1000, 9999);
            string code = $"HD-{now:yyyy}-{num}";
            if (!await contracts.CodeExistsAsync(code, cancel))
            {
                return code;
            }
        }

        // Fallback không gian số lớn hơn kèm kiểm tra va chạm
        int fallbackNum = RandomNumberGenerator.GetInt32(10000, 999999);
        return $"HD-{now:yyyy}-{fallbackNum}";
    }

    private static bool IsValidPdf(ReadOnlySpan<byte> bytes) =>
        bytes.Length > 5 && bytes.Length <= Contract.MaxPdfSizeBytes && MediaContent.Detect(bytes) == MediaType.Pdf;

    internal static ContractListItemDto ToListItemDto(Contract c)
    {
        IReadOnlyList<ContractSigner> ordered = c.Signers.OrderBy(s => s.SignOrder).ToList();
        // Bên A (bên tạo) ký trước nên đối tác là người có ô ký thứ hai; hợp đồng chỉ một người ký thì hiện người đó.
        List<ContractSigner> boxed = ordered
            .Where(s => s.Role is RecipientRole.Signer or RecipientRole.Coordinator)
            .ToList();
        string partner = (boxed.ElementAtOrDefault(1) ?? boxed.FirstOrDefault())?.FullName ?? "Chưa chọn người ký";
        string? currentSigner = ordered.FirstOrDefault(s => s.Status == SignerStatus.Current)?.FullName;

        return new ContractListItemDto(
            c.Id,
            c.Code,
            c.Title,
            partner,
            c.CreatorName,
            c.Status.ToString(),
            c.SentAt,
            c.DueAt,
            currentSigner);
    }

    private Task LogContractAsync(Contract contract, Guid? actorUserId, string action, string detail, CancellationToken cancel) =>
        audit.LogAsync(
            contract.TenantId,
            actorUserId,
            action,
            AuditResourceType,
            contract.Id.ToString(),
            new ContractAuditPayload(detail, contract.CurrentFileHash),
            cancel);

    internal static ContractEventDto ToEventDto(AuditEvent e)
    {
        string detail = e.PayloadJson is null
            ? string.Empty
            : JsonSerializer.Deserialize<ContractAuditPayload>(e.PayloadJson)?.Detail ?? string.Empty;

        return new ContractEventDto(e.CreatedAt, AuditTitles.GetValueOrDefault(e.Action, e.Action), detail, e.Hash);
    }

    /// <summary>Giải mã ảnh chữ ký từ data URL hoặc base64; trả null nếu không phải PNG hoặc quá 512 KB.</summary>
    internal static byte[]? DecodeSignaturePng(string? signaturePng)
    {
        if (string.IsNullOrWhiteSpace(signaturePng))
        {
            return null;
        }

        string base64 = signaturePng.Trim();
        if (base64.StartsWith(PngDataUrlPrefix, StringComparison.OrdinalIgnoreCase))
        {
            base64 = base64[PngDataUrlPrefix.Length..];
        }

        // Chặn trước khi giải mã: chuỗi base64 dài hơn mức 512 KB thì khỏi cấp bộ nhớ.
        if (base64.Length > (MaxSignatureBytes / 3 * 4) + 4)
        {
            return null;
        }

        byte[] buffer = new byte[base64.Length];
        if (!Convert.TryFromBase64String(base64, buffer, out int written) ||
            written <= 8 ||
            written > MaxSignatureBytes ||
            MediaContent.Detect(buffer.AsSpan(0, written)) != MediaType.Png)
        {
            return null;
        }

        return buffer[..written];
    }

    private async Task NotifyCreatorDeclinedAsync(Contract contract, ContractSigner signer, CancellationToken cancel)
    {
        try
        {
            User? creator = await users.FindByIdAsync(contract.CreatedByUserId, cancel);
            if (creator is null)
            {
                return;
            }

            string baseUrl = _smtpOptions.FrontendBaseUrl.TrimEnd('/');
            string viewUrl = $"{baseUrl}/app/contracts/{contract.Id}";
            string html = $"""
                <div style="font-family:'Segoe UI',Roboto,Arial,sans-serif;max-width:560px;margin:0 auto;color:#1f2328;line-height:1.6;">
                  <h2 style="color:#1b3a5c;margin-bottom:12px;">Hợp đồng bị từ chối ký</h2>
                  <p>Xin chào <strong>{WebUtility.HtmlEncode(creator.FullName)}</strong>,</p>
                  <p><strong>{WebUtility.HtmlEncode(signer.FullName)}</strong> ({WebUtility.HtmlEncode(signer.Email)}) đã từ chối hợp đồng <strong>{WebUtility.HtmlEncode(contract.Title)}</strong> (Mã: <code>{contract.Code}</code>). Luồng ký đã dừng.</p>
                  <p>Lý do: {WebUtility.HtmlEncode(signer.DeclineReason ?? string.Empty)}</p>
                  <p style="margin:24px 0;">
                    <a href="{viewUrl}" style="background:#1b3a5c;color:#ffffff;text-decoration:none;padding:10px 20px;border-radius:4px;display:inline-block;font-weight:600;">
                      Xem hợp đồng
                    </a>
                  </p>
                  <p style="font-size:12px;color:#5f6b7a;">Hệ thống hợp đồng điện tử Chữ Tín ({baseUrl}).</p>
                </div>
                """;

            await emailSender.SendAsync(
                new EmailMessage(creator.Email, $"[Chữ Tín] Hợp đồng bị từ chối: {contract.Code} - {contract.Title}", html),
                cancel);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Không gửi được email báo từ chối hợp đồng {ContractCode}", contract.Code);
        }
    }
}
