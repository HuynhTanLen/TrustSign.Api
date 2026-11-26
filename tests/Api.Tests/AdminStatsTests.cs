using TrustSign.Application.Modules.Identity;
using TrustSign.Application.Modules.Pki;
using TrustSign.Common.Enums;
using TrustSign.Domain.Entities.Subscriptions;
using TrustSign.Domain.IRepositories.Identity;
using TrustSign.Domain.IRepositories.Subscriptions;

namespace TrustSign.Api.Tests;

/// <summary>RPT-02: doanh thu gom theo tháng giờ Việt Nam, thuê bao còn hiệu lực gom theo gói.</summary>
public sealed class AdminStatsTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    [Fact]
    public async Task Revenue_is_grouped_by_vietnam_month_and_only_live_subscriptions_count()
    {
        // 30/11 18:00 UTC đã là 01/12 giờ Việt Nam.
        DateTimeOffset now = new(2026, 11, 30, 18, 0, 0, TimeSpan.Zero);
        Plan basic = Plan.Create("Cơ bản", 300_000, 30, 50, false, true, now).Value;
        Invoice Paid(DateTimeOffset at)
        {
            Invoice invoice = Invoice.Create("INV" + Guid.NewGuid().ToString("N")[..6], Guid.NewGuid(), basic, Guid.NewGuid(), at, TimeSpan.FromHours(24));
            invoice.MarkPaid(at.ToUnixTimeSeconds(), null, at);
            return invoice;
        }

        IAdminDirectoryRepository directory = Stub.Create<IAdminDirectoryRepository>(new()
        {
            ["ListTenantsAsync"] = _ => Task.FromResult<IReadOnlyList<AdminTenantRow>>(
            [
                new(Guid.NewGuid(), "A", null, "a@x.vn", "Cơ bản", SubscriptionStatus.Active, 1, TenantStatus.Active, null, now.AddDays(-40)),
                new(Guid.NewGuid(), "B", null, "b@x.vn", "Cơ bản", SubscriptionStatus.Expired, 1, TenantStatus.Active, null, now.AddDays(-3)),
                new(Guid.NewGuid(), "C", null, "c@x.vn", "Dùng thử", SubscriptionStatus.Trial, 1, TenantStatus.Active, null, now),
            ]),
        });
        IInvoiceRepository invoices = Stub.Create<IInvoiceRepository>(new()
        {
            ["ListPaidSinceAsync"] = _ => Task.FromResult<IReadOnlyList<Invoice>>(
            [
                Paid(now),                 // tháng 12 giờ Việt Nam
                Paid(now.AddHours(-1)),    // 30/11 17:00 UTC = 01/12 00:00 giờ Việt Nam
                Paid(now.AddHours(-2)),    // 30/11 23:00 giờ Việt Nam
            ]),
        });
        IPlanRepository plans = Stub.Create<IPlanRepository>(new()
        {
            ["ListAsync"] = _ => Task.FromResult<IReadOnlyList<Plan>>([basic]),
        });
        IPkiService pki = Stub.Create<IPkiService>(new()
        {
            ["CountCertificatesAsync"] = _ => Task.FromResult((7, 1)),
        });

        AdminService service = new(
            directory,
            Stub.Create<IUserRepository>([]),
            Stub.Create<ITenantRepository>([]),
            Stub.Create<IRefreshTokenRepository>([]),
            Stub.Create<IIdentityVerificationRepository>([]),
            Stub.Create<ISubscriptionRepository>([]),
            plans,
            invoices,
            pki,
            new InMemoryAuditLogger(),
            new FixedClock(now));

        AdminStatsDto stats = await service.GetStatsAsync(Cancel);

        Assert.Equal(3, stats.Tenants);
        Assert.Equal(2, stats.PaidInvoicesThisMonth);
        Assert.Equal(600_000, stats.RevenueThisMonth);
        Assert.Equal(12, stats.Revenue12m.Count);
        Assert.Equal(new MonthAmountDto("2026-12", 600_000), stats.Revenue12m[^1]);
        Assert.Equal(new MonthAmountDto("2026-11", 300_000), stats.Revenue12m[^2]);
        Assert.Equal(
            [new PlanSubscriptionsDto("Cơ bản", 300_000, 1), new PlanSubscriptionsDto("Dùng thử", 0, 1)],
            stats.SubscriptionsByPlan);
        Assert.Equal((7, 1), (stats.CertificatesIssued, stats.CertificatesRevoked));
        Assert.Equal("C", stats.RecentTenants[0].Name);
    }
}
