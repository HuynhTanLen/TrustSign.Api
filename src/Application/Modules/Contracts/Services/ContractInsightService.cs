using System.Security.Cryptography;
using TrustSign.Application.Modules.Audit;
using TrustSign.Application.Modules.Media;
using TrustSign.Application.Modules.Pki;
using TrustSign.Application.Modules.Subscriptions;
using TrustSign.Application.Shared;
using TrustSign.Common;
using TrustSign.Common.Enums;
using TrustSign.Common.Errors;
using TrustSign.Domain.Entities.Audit;
using TrustSign.Domain.Entities.Contracts;
using TrustSign.Domain.IRepositories.Contracts;

namespace TrustSign.Application.Modules.Contracts;

internal sealed class ContractInsightService(
    IContractRepository contracts,
    IMediaStorage fileStorage,
    IPdfSignatureVerifier signatureVerifier,
    IAuditLogger audit,
    ISubscriptionService subscriptions,
    TimeProvider timeProvider) : IContractInsightService
{
    private const int MonthsOnDashboard = 6;
    private const int DueSoonListSize = 5;
    private static readonly TimeSpan DueSoonWindow = TimeSpan.FromHours(24);

    public async Task<VerifyResultDto> VerifyFileAsync(byte[] pdf, CancellationToken cancel)
    {
        IReadOnlyList<PdfSignatureInfo> signatures = await signatureVerifier.InspectAsync(pdf, cancel);
        Guid? contractId = signatures.Select(s => s.ContractId).FirstOrDefault(id => id is not null);
        if (contractId is { } id)
        {
            return await BuildAsync(await contracts.FindByIdAsync(id, cancel), signatures, "Signature", cancel);
        }

        // File không có chữ ký của Chữ Tín (hợp đồng ký trước khi có PAdES): chỉ nhận ra khi trùng từng byte với bản đã ký đã lưu.
        Contract? byHash = signatures.Count == 0
            ? await contracts.FindBySignedFileHashAsync(Convert.ToHexStringLower(SHA256.HashData(pdf)), cancel)
            : null;
        return await BuildAsync(byHash, signatures, byHash is null ? null : "FileHash", cancel);
    }

    public async Task<Result<VerifyResultDto>> VerifyByCodeAsync(Guid tenantId, string code, CancellationToken cancel)
    {
        Contract? contract = await contracts.FindByCodeAsync(tenantId, code.Trim().ToUpperInvariant(), cancel);
        if (contract is null)
        {
            return ContractErrors.ContractNotFound;
        }

        byte[]? signed = contract.HasSignedFile ? await fileStorage.ReadAsync(contract.SignedStorageKey, cancel) : null;
        IReadOnlyList<PdfSignatureInfo> signatures = signed is null ? [] : await signatureVerifier.InspectAsync(signed, cancel);
        return await BuildAsync(contract, signatures, "Code", cancel);
    }

    private async Task<VerifyResultDto> BuildAsync(
        Contract? contract,
        IReadOnlyList<PdfSignatureInfo> signatures,
        string? matchedBy,
        CancellationToken cancel)
    {
        List<VerifiedSignatureDto> signatureDtos = signatures.Select(s =>
        {
            ContractSigner? signer = contract?.Signers.FirstOrDefault(x =>
                string.Equals(x.Email, s.SignerEmail, StringComparison.OrdinalIgnoreCase));
            return new VerifiedSignatureDto(
                s.SignerName,
                s.Issuer,
                s.SerialNumber,
                s.SignedAt,
                s.IntegrityValid && s.TrustedChain,
                s.Revoked ? "Revoked" : "Valid",
                signer?.Organization,
                signer?.Title);
        }).ToList();

        if (contract is null)
        {
            return new VerifyResultDto("NotFound", null, null, signatureDtos, []);
        }

        IReadOnlyList<AuditEvent> chain = await audit.ListForResourceAsync(
            contract.TenantId, ContractService.AuditResourceType, contract.Id.ToString(), cancel);
        // Mỗi mắt xích hợp lệ khi chuỗi từ đầu đến nó kiểm đúng, nên mọi mắt xích sau chỗ bị sửa đều báo sai.
        List<VerifiedEventDto> events = chain
            .Select((e, i) => new VerifiedEventDto(
                i + 1,
                ContractService.ToEventDto(e).Title,
                e.PrevHash,
                e.Hash,
                AuditEvent.VerifyChain(chain.Take(i + 1).ToList())))
            .ToList();

        // Phần nối sau chữ ký cuối chỉ tính là bị sửa khi nó làm trang hiển thị khác đi; còn lại chỉ cảnh báo.
        bool tampered = signatures.Any(s => !s.IntegrityValid || !s.TrustedChain)
                        || (signatures.Count > 0 && signatures[^1].PagesChangedAfter)
                        || events.Any(e => !e.Ok);
        List<ContractSigner> required = contract.Signers.Where(s => s.Role == RecipientRole.Signer).ToList();

        return new VerifyResultDto(
            tampered ? "Tampered" : "Valid",
            contract.Code,
            contract.Title,
            signatureDtos,
            events,
            matchedBy,
            !tampered && signatures.Count > 0 && !signatures[^1].CoversWholeDocument,
            contract.Status.ToString(),
            required.Count(s => s.Status == SignerStatus.Signed),
            required.Count);
    }

    public async Task<TenantStatsDto> GetTenantStatsAsync(Guid tenantId, Guid actorUserId, TenantRole actorRole, CancellationToken cancel)
    {
        Guid? creatorFilter = actorRole == TenantRole.Employee ? actorUserId : null;
        // shortcut: tải mọi hợp đồng của doanh nghiệp rồi đếm trong bộ nhớ, đủ cho quy mô khóa luận; nhiều chục nghìn hợp đồng thì chuyển sang GROUP BY trong SQL.
        IReadOnlyList<Contract> all = await contracts.ListByTenantAsync(tenantId, creatorFilter, null, null, cancel);
        DateTimeOffset now = timeProvider.GetUtcNow();
        string thisMonth = ReportMonths.Key(now);

        List<Contract> pending = all
            .Where(c => c.Status is ContractStatus.Pending or ContractStatus.Signing)
            .OrderBy(c => c.DueAt ?? DateTimeOffset.MaxValue)
            .ToList();

        Dictionary<string, int> createdByMonth = all
            .GroupBy(c => ReportMonths.Key(c.CreatedAt))
            .ToDictionary(g => g.Key, g => g.Count());

        Result<CurrentSubscriptionDto> subscription = await subscriptions.GetCurrentSubscriptionAsync(tenantId, cancel);

        return new TenantStatsDto(
            all.Count,
            pending.Count,
            pending.Count(c => c.DueAt is { } due && due - now <= DueSoonWindow),
            all.Count(c => c.Status == ContractStatus.Completed && c.CompletedAt is { } at && ReportMonths.Key(at) == thisMonth),
            subscription.IsSuccess ? subscription.Value.QuotaUsed : 0,
            subscription.IsSuccess ? subscription.Value.QuotaLimit : 0,
            ReportMonths.Last(MonthsOnDashboard, now).Select(m => new MonthCountDto(m, createdByMonth.GetValueOrDefault(m))).ToList(),
            all.GroupBy(c => c.Status).OrderBy(g => g.Key).Select(g => new StatusCountDto(g.Key.ToString(), g.Count())).ToList(),
            pending.Take(DueSoonListSize).Select(ContractService.ToListItemDto).ToList());
    }
}
