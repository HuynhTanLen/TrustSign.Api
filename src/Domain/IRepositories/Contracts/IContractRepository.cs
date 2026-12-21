using TrustSign.Common.Enums;
using TrustSign.Domain.Entities.Contracts;

namespace TrustSign.Domain.IRepositories.Contracts;

public interface IContractRepository
{
    /// <summary>
    /// Liệt kê hợp đồng của doanh nghiệp <paramref name="tenantId"/> (kèm danh sách người ký).
    /// </summary>
    Task<IReadOnlyList<Contract>> ListByTenantAsync(
        Guid tenantId,
        string? query,
        ContractStatus? status,
        CancellationToken cancel);

    /// <summary>Tìm hợp đồng (kèm người ký) thuộc đúng doanh nghiệp <paramref name="tenantId"/> (TC10, TC14).</summary>
    Task<Contract?> FindByIdAsync(Guid tenantId, Guid contractId, CancellationToken cancel);

    /// <summary>Tìm hợp đồng (kèm người ký) theo ID.</summary>
    Task<Contract?> FindByIdAsync(Guid contractId, CancellationToken cancel);

    /// <summary>Tìm hợp đồng (kèm người ký) theo mã, trong đúng doanh nghiệp <paramref name="tenantId"/> (F12).</summary>
    Task<Contract?> FindByCodeAsync(Guid tenantId, string code, CancellationToken cancel);

    /// <summary>
    /// Hợp đồng có bản đã ký hiện hành trùng mã băm SHA-256 <paramref name="sha256Hex"/>, ở mọi doanh nghiệp (F12, file ký trước khi có PAdES).
    /// </summary>
    Task<Contract?> FindBySignedFileHashAsync(string sha256Hex, CancellationToken cancel);

    Task<bool> CodeExistsAsync(string code, CancellationToken cancel);

    Task AddAsync(Contract contract, CancellationToken cancel);

    Task ReplaceSignersAsync(Contract contract, IReadOnlyList<ContractSigner> newSigners, CancellationToken cancel);

    /// <summary>Quét và chuyển trạng thái các hợp đồng quá hạn sang Expired; trả các hợp đồng vừa đổi để báo người tạo.</summary>
    Task<IReadOnlyList<Contract>> ExpireDueAsync(DateTimeOffset now, CancellationToken cancel);

    /// <summary>Hợp đồng đang chờ ký (kèm người ký) có hạn ký trong khoảng (<paramref name="now"/>, <paramref name="until"/>] mà chưa nhắc.</summary>
    Task<IReadOnlyList<Contract>> ListDueReminderCandidatesAsync(DateTimeOffset now, DateTimeOffset until, CancellationToken cancel);

    Task SaveChangesAsync(CancellationToken cancel);
}
