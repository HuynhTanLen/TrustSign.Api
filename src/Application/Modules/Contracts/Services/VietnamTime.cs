namespace TrustSign.Application.Modules.Contracts;

/// <summary>
/// Giờ Việt Nam (Asia/Ho_Chi_Minh) để in trong email và PDF; dữ liệu lưu theo UTC. Dùng +07:00 cố định vì Việt Nam không
/// đổi giờ mùa hè, và image Linux tối giản có thể thiếu tzdata khiến tra múi giờ theo tên bị lỗi.
/// </summary>
internal static class VietnamTime
{
    public static readonly TimeSpan Offset = TimeSpan.FromHours(7);

    public static string Format(DateTimeOffset value) => value.ToOffset(Offset).ToString("dd/MM/yyyy HH:mm");
}
