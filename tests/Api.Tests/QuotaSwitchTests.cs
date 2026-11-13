using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TrustSign.Application.Modules.Subscriptions;

namespace TrustSign.Api.Tests;

/// <summary>Cờ Subscriptions:EnforceQuota: tắt thì gửi ký không bị trừ hạn mức hay chặn theo thuê bao.</summary>
public sealed class QuotaSwitchTests
{
    private static ServiceProvider Build(string? enforce)
    {
        Dictionary<string, string?> settings = enforce is null ? [] : new() { ["Subscriptions:EnforceQuota"] = enforce };
        IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        return new ServiceCollection().AddSingleton(config).AddSubscriptionsModule().BuildServiceProvider();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("false")]
    public async Task Quota_is_not_enforced_by_default_or_when_switched_off(string? enforce)
    {
        using ServiceProvider sp = Build(enforce);
        using IServiceScope scope = sp.CreateScope();
        IQuotaService quota = scope.ServiceProvider.GetRequiredService<IQuotaService>();

        // Doanh nghiệp không có thuê bao nào vẫn gửi được: không gọi tới cơ sở dữ liệu.
        Assert.True(await quota.HasAvailableQuotaAsync(Guid.NewGuid(), TestContext.Current.CancellationToken));
        Assert.True((await quota.ConsumeQuotaAsync(Guid.NewGuid(), TestContext.Current.CancellationToken)).IsSuccess);
    }
}
