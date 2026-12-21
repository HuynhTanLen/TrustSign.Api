namespace TrustSign.Application.Modules.Subscriptions;

public interface ISubscriptionReminderService
{
    /// <summary>Email cho chủ tài khoản khi gói còn tối đa 3 ngày và khi gói đã hết hạn (F24); tiến trình nền gọi định kỳ. Trả số email vừa gửi.</summary>
    Task<int> SendDueAsync(CancellationToken cancel = default);
}
