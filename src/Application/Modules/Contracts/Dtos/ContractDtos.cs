using TrustSign.Common.Enums;

namespace TrustSign.Application.Modules.Contracts;

public sealed record ContractListItemDto(
    Guid Id,
    string Code,
    string Title,
    string Partner,
    string CreatorName,
    string Status,
    DateTimeOffset? SentAt,
    DateTimeOffset? DueAt,
    string? CurrentSigner);

public sealed record ContractSignerDto(
    int Order,
    string FullName,
    string Email,
    string Status,
    DateTimeOffset? SignedAt,
    string? DeclineReason,
    int PageNumber,
    float BoxX,
    float BoxY,
    float BoxWidth,
    float BoxHeight,
    string Role = nameof(RecipientRole.Signer),
    string? Phone = null,
    string? Organization = null,
    string? Title = null);

public sealed record ContractSignatureDto(
    string SignerName,
    string SignerEmail,
    string Issuer,
    string Serial,
    DateTimeOffset SignedAt,
    string? TimestampAuthority,
    bool Valid);

public sealed record ContractEventDto(
    DateTimeOffset At,
    string Title,
    string Detail,
    string Hash);

public sealed record ContractDetailDto(
    Guid Id,
    string Code,
    string Title,
    string Partner,
    string CreatorName,
    string Status,
    DateTimeOffset? SentAt,
    DateTimeOffset? DueAt,
    string? CurrentSigner,
    IReadOnlyList<ContractSignerDto> Signers,
    IReadOnlyList<ContractSignatureDto> Signatures,
    IReadOnlyList<ContractEventDto> Events,
    string? DocumentUrl,
    long? ContractValue = null);

/// <summary>
/// Soạn từ mẫu đã lưu (<paramref name="TemplateId"/>) hoặc từ nội dung soạn một lần (<paramref name="Content"/>,
/// mẫu trong kho hay mẫu đã chỉnh); có Content thì không đọc và không lưu mẫu nào.
/// </summary>
public sealed record CreateFromTemplateRequestDto(
    Guid? TemplateId,
    string Title,
    Dictionary<string, string>? Values,
    IReadOnlyList<SetSignerItemDto>? Signers = null,
    string? Content = null);

public sealed record CreatedContractResponseDto(Guid ContractId);

public sealed record SetSignerItemDto(
    string FullName,
    string Email,
    int? Order = null,
    int? PageNumber = null,
    float? BoxX = null,
    float? BoxY = null,
    float? BoxWidth = null,
    float? BoxHeight = null,
    RecipientRole Role = RecipientRole.Signer,
    string? Phone = null,
    string? Organization = null,
    string? Title = null);

public sealed record SetSignersRequestDto(IReadOnlyList<SetSignerItemDto> Signers);

/// <summary><paramref name="ContractValue"/>: giá trị hợp đồng (đồng), bắt buộc khi doanh nghiệp có quy tắc duyệt theo ngưỡng.</summary>
public sealed record SendContractRequestDto(DateTimeOffset DueAt, long? ContractValue = null);

