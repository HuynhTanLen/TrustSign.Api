namespace TrustSign.Application.Modules.Contracts;

/// <summary>Một chữ ký trên trang xác minh (F12). CertificateStatus: "Valid" hoặc "Revoked".</summary>
public sealed record VerifiedSignatureDto(
    string SignerName,
    string Issuer,
    string Serial,
    DateTimeOffset SignedAt,
    bool Intact,
    string CertificateStatus,
    string? Organization,
    string? Title);

/// <summary>Một mắt xích nhật ký hash-chain; Ok = false từ mắt xích bị sửa trở đi.</summary>
public sealed record VerifiedEventDto(int Index, string Title, string PrevHash, string Hash, bool Ok);

/// <summary>Kết quả xác minh (F12). Outcome: "Valid", "Tampered" hoặc "NotFound".</summary>
public sealed record VerifyResultDto(
    string Outcome,
    string? ContractCode,
    string? ContractTitle,
    IReadOnlyList<VerifiedSignatureDto> Signatures,
    IReadOnlyList<VerifiedEventDto> Events);

public sealed record MonthCountDto(string Month, int Count);

public sealed record StatusCountDto(string Status, int Count);

/// <summary>Bảng điều khiển doanh nghiệp (F13, F25, RPT-01).</summary>
public sealed record TenantStatsDto(
    int TotalContracts,
    int Pending,
    int PendingDueSoon,
    int CompletedThisMonth,
    int QuotaUsed,
    int QuotaLimit,
    IReadOnlyList<MonthCountDto> Monthly,
    IReadOnlyList<StatusCountDto> ByStatus,
    IReadOnlyList<ContractListItemDto> DueSoon);
