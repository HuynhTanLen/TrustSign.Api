using System.Net;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TrustSign.Application.Modules.Contracts;
using TrustSign.Application.Modules.Notifications;
using TrustSign.Common.Enums;
using TrustSign.Domain.Entities.Identity;
using TrustSign.Domain.Entities.Subscriptions;
using TrustSign.Domain.IRepositories.Identity;
using TrustSign.Domain.IRepositories.Subscriptions;

namespace TrustSign.Application.Modules.Subscriptions;

internal sealed class SubscriptionReminderService(
    ISubscriptionRepository subscriptions,
    IPlanRepository plans,
    ITenantRepository tenants,
    IUserRepository users,
    IEmailSender emailSender,
    IOptions<SmtpOptions> smtpOptions,
    TimeProvider timeProvider,
    ILogger<SubscriptionReminderService> logger) : ISubscriptionReminderService
{
    public async Task<int> SendDueAsync(CancellationToken cancel = default)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        int sent = 0;
        foreach (Subscription sub in await subscriptions.ListExpiringBetweenAsync(now - Subscription.ReminderWindow, now + Subscription.ReminderWindow, cancel))
        {
            // Gửi lỗi thì chưa đánh dấu, lượt quét sau thử lại.
            if ((sub.NeedsExpiringNotice(now) || sub.NeedsExpiredNotice(now)) && await TrySendAsync(sub, now, cancel))
            {
                sub.MarkNoticeSent(now);
                await subscriptions.SaveChangesAsync(cancel);
                sent++;
            }
        }

        return sent;
    }

    private async Task<bool> TrySendAsync(Subscription sub, DateTimeOffset now, CancellationToken cancel)
    {
        Tenant? tenant = await tenants.FindByIdAsync(sub.TenantId, cancel);
        if (tenant is not { Status: TenantStatus.Active } ||
            await users.FindByIdAsync(tenant.CreatedByUserId, cancel) is not { } owner)
        {
            return false;
        }

        string planName = (await plans.FindByIdAsync(sub.PlanId, cancel))?.Name ?? "dịch vụ";
        bool expired = now >= sub.ExpiresAt;
        string heading = $"Gói {planName} {(expired ? "đã hết hạn" : "sắp hết hạn")}";
        string billingUrl = $"{smtpOptions.Value.FrontendBaseUrl.TrimEnd('/')}/app/billing";
        string html = $"""
            <div style="font-family:'Segoe UI',Roboto,Arial,sans-serif;max-width:560px;margin:0 auto;color:#1f2328;line-height:1.6;">
              <h2 style="color:#1b3a5c;margin-bottom:12px;">{WebUtility.HtmlEncode(heading)}</h2>
              <p>Xin chào <strong>{WebUtility.HtmlEncode(owner.FullName)}</strong>,</p>
              <p>Gói {WebUtility.HtmlEncode(planName)} của <strong>{WebUtility.HtmlEncode(tenant.Name)}</strong> {(expired ? "đã hết hạn lúc" : "sẽ hết hạn lúc")} <strong>{VietnamTime.Format(sub.ExpiresAt)}</strong>.</p>
              <p>Khi gói hết hạn, doanh nghiệp không gửi được hợp đồng mới. Các hợp đồng đã gửi vẫn ký tiếp bình thường.</p>
              <p style="margin:24px 0;"><a href="{billingUrl}" style="background:#1b3a5c;color:#ffffff;text-decoration:none;padding:10px 20px;border-radius:4px;display:inline-block;font-weight:600;">Xem gói và thanh toán</a></p>
            </div>
            """;

        try
        {
            await emailSender.SendAsync(new EmailMessage(owner.Email, $"[Chữ Tín] {heading}", html), cancel);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Không gửi được email nhắc hạn gói của doanh nghiệp {TenantId}", sub.TenantId);
            return false;
        }
    }
}
