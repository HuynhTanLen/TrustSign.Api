namespace TrustSign.Application.Modules.Subscriptions;

public sealed class QuotaOptions
{
    public const string SectionName = "Subscriptions";

    /// <summary>
    /// Bật thì gửi ký trừ hạn mức của gói và chặn khi hết hạn mức hoặc hết thuê bao. Tắt (mặc định, giai đoạn hoàn thiện
    /// luồng hợp đồng) thì gửi ký không bị giới hạn; thuê bao, gói và thanh toán vẫn chạy bình thường.
    /// </summary>
    public bool EnforceQuota { get; set; }
}
