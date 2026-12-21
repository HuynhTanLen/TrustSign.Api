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
public sealed record VerifiedEventDto(int Index, string Title, string PrevHash, string Hash, bool Ok, DateTimeOffset At);

/// <summary>
/// Kết quả xác minh (F12). Outcome: "Valid", "Tampered" hoặc "NotFound". MatchedBy cho biết nhận ra hợp đồng bằng gì:
/// "Signature" (chứng thư trong chữ ký PAdES), "FileHash" (file trùng mã băm, không có chữ ký số), "Code" hoặc null.
/// ChangedAfterSigning: file được lưu thêm sau chữ ký cuối nhưng trang không đổi (cảnh báo, vẫn Valid).
/// ContractStatus và số người đã ký là hiện trạng trong hệ thống, có thể mới hơn file đang kiểm.
/// </summary>
public sealed record VerifyResultDto(
    string Outcome,
    string? ContractCode,
    string? ContractTitle,
    IReadOnlyList<VerifiedSignatureDto> Signatures,
    IReadOnlyList<VerifiedEventDto> Events,
    string? MatchedBy = null,
    bool ChangedAfterSigning = false,
    string? ContractStatus = null,
    int SignedCount = 0,
    int SignerCount = 0);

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
