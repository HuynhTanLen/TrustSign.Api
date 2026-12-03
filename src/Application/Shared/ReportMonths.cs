namespace TrustSign.Application.Shared;

/// <summary>Gom số liệu thống kê theo tháng lịch Việt Nam (UTC+7), khóa tháng dạng "yyyy-MM" như giao diện dùng.</summary>
internal static class ReportMonths
{
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

    public static string Key(DateTimeOffset at) => at.ToOffset(VietnamOffset).ToString("yyyy-MM");

    /// <summary><paramref name="count"/> tháng gần nhất tính cả tháng hiện tại, cũ trước mới sau.</summary>
    public static IReadOnlyList<string> Last(int count, DateTimeOffset now)
    {
        DateTimeOffset local = now.ToOffset(VietnamOffset);
        DateTimeOffset firstOfMonth = new(local.Year, local.Month, 1, 0, 0, 0, VietnamOffset);
        return Enumerable.Range(0, count).Select(i => firstOfMonth.AddMonths(i - count + 1).ToString("yyyy-MM")).ToList();
    }

    /// <summary>Thời điểm bắt đầu tháng xa nhất trong <see cref="Last"/>, để lọc dữ liệu cần lấy.</summary>
    public static DateTimeOffset StartOf(int count, DateTimeOffset now)
    {
        DateTimeOffset local = now.ToOffset(VietnamOffset);
        // Npgsql chỉ ghi được mốc thời gian UTC vào cột timestamptz.
        return new DateTimeOffset(local.Year, local.Month, 1, 0, 0, 0, VietnamOffset).AddMonths(1 - count).ToUniversalTime();
    }
}
