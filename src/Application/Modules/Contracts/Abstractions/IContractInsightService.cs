using TrustSign.Common;
using TrustSign.Common.Enums;

namespace TrustSign.Application.Modules.Contracts;

/// <summary>Xác minh hợp đồng (F12) và thống kê doanh nghiệp (RPT-01).</summary>
public interface IContractInsightService
{
    /// <summary>
    /// Xác minh một file PDF bất kỳ ai tải lên: kiểm chữ ký PAdES, tìm hợp đồng qua chứng thư và kiểm nhật ký của nó.
    /// Công khai vì người tải lên vốn đã cầm nội dung file.
    /// </summary>
    Task<VerifyResultDto> VerifyFileAsync(byte[] pdf, CancellationToken cancel);

    /// <summary>Xác minh bản đã ký hiện hành theo mã, chỉ trong doanh nghiệp của người hỏi (mã ngắn nên không công khai).</summary>
    Task<Result<VerifyResultDto>> VerifyByCodeAsync(Guid tenantId, string code, CancellationToken cancel);

    /// <summary>Số liệu bảng điều khiển; Nhân viên chỉ tính hợp đồng mình tạo (TC20).</summary>
    Task<TenantStatsDto> GetTenantStatsAsync(Guid tenantId, Guid actorUserId, TenantRole actorRole, CancellationToken cancel);
}
