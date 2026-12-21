using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TrustSign.Application.Modules.Notifications;
using TrustSign.Application.Modules.Subscriptions;
using TrustSign.Domain.Entities.Identity;
using TrustSign.Domain.Entities.Subscriptions;
using TrustSign.Domain.IRepositories.Identity;
using TrustSign.Domain.IRepositories.Subscriptions;

namespace TrustSign.Api.Tests;

/// <summary>Email nhắc gói sắp hết hạn và báo gói đã hết hạn (F24, NTF-02).</summary>
public sealed class SubscriptionReminderTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private readonly Clock _clock = new() { Now = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero) };
    private readonly List<EmailMessage> _sent = [];
    private readonly Plan _plan;
    private readonly Subscription _sub;
    private readonly SubscriptionReminderService _service;
    private bool _smtpDown;

    public SubscriptionReminderTests()
    {
        User owner = User.CreateAdmin("chu@a.vn", "Trần Chủ", "x", _clock.Now);
        Tenant tenant = Tenant.Create("Công ty A & B", null, null, null, owner.Id, _clock.Now);
        _plan = Plan.Create("Cơ bản", 199_000, 30, 30, isTrial: false, isActive: true, _clock.Now).Value;
        _sub = Subscription.StartTrial(tenant.Id, _plan, _clock.Now);
        _sub.ApplyPaidPlan(_plan, _clock.Now); // hết hạn 31/12/2026 16:00 giờ Việt Nam

        _service = new SubscriptionReminderService(
            Stub.Create<ISubscriptionRepository>(new()
            {
                [nameof(ISubscriptionRepository.ListExpiringBetweenAsync)] = a => Task.FromResult<IReadOnlyList<Subscription>>(
                    _sub.ExpiresAt >= (DateTimeOffset)a[0]! && _sub.ExpiresAt <= (DateTimeOffset)a[1]! ? [_sub] : []),
            }),
            Stub.Create<IPlanRepository>(new() { [nameof(IPlanRepository.FindByIdAsync)] = _ => Task.FromResult<Plan?>(_plan) }),
            Stub.Create<ITenantRepository>(new() { [nameof(ITenantRepository.FindByIdAsync)] = _ => Task.FromResult<Tenant?>(tenant) }),
            Stub.Create<IUserRepository>(new() { [nameof(IUserRepository.FindByIdAsync)] = _ => Task.FromResult<User?>(owner) }),
            Stub.Create<IEmailSender>(new()
            {
                [nameof(IEmailSender.SendAsync)] = a =>
                {
                    if (_smtpDown)
                    {
                        return Task.FromException(new InvalidOperationException("smtp"));
                    }

                    _sent.Add((EmailMessage)a[0]!);
                    return Task.CompletedTask;
                },
            }),
            Options.Create(new SmtpOptions { FrontendBaseUrl = "https://web.test/" }),
            _clock,
            NullLogger<SubscriptionReminderService>.Instance);
    }

    [Fact]
    public async Task Owner_is_reminded_once_before_and_once_after_expiry()
    {
        _clock.Now = _sub.ExpiresAt.AddDays(-4);
        Assert.Equal(0, await _service.SendDueAsync(Cancel));

        _clock.Now = _sub.ExpiresAt.AddDays(-3);
        Assert.Equal(1, await _service.SendDueAsync(Cancel));
        Assert.Equal(0, await _service.SendDueAsync(Cancel));
        EmailMessage soon = Assert.Single(_sent);
        Assert.Equal("chu@a.vn", soon.To);
        Assert.Contains("sắp hết hạn", soon.Subject);
        Assert.Contains("31/12/2026 16:00", soon.HtmlBody);
        Assert.Contains("https://web.test/app/billing", soon.HtmlBody);
        Assert.Contains("A &amp; B", soon.HtmlBody);

        _clock.Now = _sub.ExpiresAt;
        Assert.Equal(1, await _service.SendDueAsync(Cancel));
        Assert.Equal(0, await _service.SendDueAsync(Cancel));
        Assert.Contains("đã hết hạn", _sent[^1].Subject);
    }

    [Fact]
    public async Task Renewed_subscription_is_reminded_again_for_the_new_period()
    {
        _clock.Now = _sub.ExpiresAt.AddDays(-1);
        await _service.SendDueAsync(Cancel);

        _sub.ApplyPaidPlan(_plan, _clock.Now);
        Assert.Equal(0, await _service.SendDueAsync(Cancel));

        _clock.Now = _sub.ExpiresAt.AddDays(-1);
        Assert.Equal(1, await _service.SendDueAsync(Cancel));
    }

    [Fact]
    public async Task Failed_email_is_retried_on_the_next_run()
    {
        _clock.Now = _sub.ExpiresAt.AddDays(-1);
        _smtpDown = true;
        Assert.Equal(0, await _service.SendDueAsync(Cancel));

        _smtpDown = false;
        Assert.Equal(1, await _service.SendDueAsync(Cancel));
    }

    [Fact]
    public async Task Subscription_that_expired_long_ago_gets_no_email()
    {
        _clock.Now = _sub.ExpiresAt.AddDays(4);
        Assert.Equal(0, await _service.SendDueAsync(Cancel));
        Assert.Empty(_sent);
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
