using TrustSign.Common;

namespace TrustSign.Application.Modules.Subscriptions;

/// <summary>Hạn mức khi <see cref="QuotaOptions.EnforceQuota"/> tắt: luôn còn lượt và không trừ gì.</summary>
internal sealed class UnmeteredQuotaService : IQuotaService
{
    public Task<bool> HasAvailableQuotaAsync(Guid tenantId, CancellationToken cancel = default) => Task.FromResult(true);

    public Task<Result> ConsumeQuotaAsync(Guid tenantId, CancellationToken cancel = default) => Task.FromResult(Result.Success());
}
