using TrustSign.Common;
using TrustSign.Common.Enums;

namespace TrustSign.Application.Modules.Contracts;

public interface IContractService
{
    Task<Result<IReadOnlyList<ContractListItemDto>>> ListAsync(
        Guid tenantId,
        Guid actorUserId,
        TenantRole actorRole,
        string? query,
        string? status,
        CancellationToken cancel = default);

    Task<Result<ContractDetailDto>> GetByIdAsync(
        Guid tenantId,
        Guid actorUserId,
        TenantRole actorRole,
        Guid contractId,
        CancellationToken cancel = default);

    Task<Result<CreatedContractResponseDto>> CreateFromTemplateAsync(
        Guid tenantId,
        Guid userId,
        CreateFromTemplateRequestDto request,
        CancellationToken cancel = default);

    Task<Result<CreatedContractResponseDto>> UploadDraftAsync(
        Guid tenantId,
        Guid userId,
        string title,
        ReadOnlyMemory<byte> pdfBytes,
        IReadOnlyList<SetSignerItemDto>? signers,
        CancellationToken cancel = default);

    /// <summary>
    /// Kiểm file trước khi tạo hợp đồng, không lưu gì: phải là PDF hợp lệ và chưa có chữ ký số.
    /// Lỗi trả về phân biệt file đã ký trên Chữ Tín với file ký ở nơi khác.
    /// </summary>
    Task<Result> CheckUploadAsync(ReadOnlyMemory<byte> pdfBytes, CancellationToken cancel = default);

    Task<Result> SetSignersAsync(
        Guid tenantId,
        Guid actorUserId,
        TenantRole actorRole,
        Guid contractId,
        SetSignersRequestDto request,
        CancellationToken cancel = default);

    Task<Result> SendForSigningAsync(
        Guid tenantId,
        Guid actorUserId,
        TenantRole actorRole,
        Guid contractId,
        SendContractRequestDto request,
        CancellationToken cancel = default);

    /// <summary>Trình hợp đồng Nháp cho chủ doanh nghiệp hoặc quản lý hợp đồng duyệt, báo họ qua email.</summary>
    Task<Result> SubmitForApprovalAsync(
        Guid tenantId,
        Guid actorUserId,
        TenantRole actorRole,
        Guid contractId,
        CancellationToken cancel = default);

    /// <summary>Trả hợp đồng đang chờ duyệt về Nháp kèm lý do, báo người soạn qua email.</summary>
    Task<Result> ReturnForRevisionAsync(
        Guid tenantId,
        Guid actorUserId,
        TenantRole actorRole,
        Guid contractId,
        string reason,
        CancellationToken cancel = default);

    Task<Result> CancelAsync(
        Guid tenantId,
        Guid actorUserId,
        TenantRole actorRole,
        Guid contractId,
        CancellationToken cancel = default);

    /// <summary>Gửi lại email mời cho người đang tới lượt ký/duyệt.</summary>
    Task<Result> RemindCurrentSignerAsync(
        Guid tenantId,
        Guid actorUserId,
        TenantRole actorRole,
        Guid contractId,
        CancellationToken cancel = default);

    Task<Result<byte[]>> GetDocumentBytesByTokenAsync(
        Guid contractId,
        string token,
        CancellationToken cancel = default);

    /// <param name="agreed">Người ký xác nhận đã đọc và đồng ý; false thì từ chối ghi nhận.</param>
    Task<Result> ProcessSignOrApproveAsync(
        Guid contractId,
        Guid signerId,
        string? signaturePng,
        bool agreed,
        CancellationToken cancel = default);

    /// <summary>Chuyển các hợp đồng quá hạn sang Hết hạn và báo người tạo; tiến trình nền gọi định kỳ. Trả số hợp đồng vừa hết hạn.</summary>
    Task<int> ExpireDueAsync(CancellationToken cancel = default);

    /// <summary>Người điều phối khai báo người duyệt/ký của bên mình rồi chuyển lượt cho người đầu tiên.</summary>
    Task<Result> CoordinateAsync(
        Guid contractId,
        Guid signerId,
        IReadOnlyList<SetSignerItemDto> recipients,
        CancellationToken cancel = default);

    Task<Result> DeclineAsync(
        Guid contractId,
        Guid signerId,
        string reason,
        CancellationToken cancel = default);
}
