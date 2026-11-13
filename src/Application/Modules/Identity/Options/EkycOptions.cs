namespace TrustSign.Application.Modules.Identity;

public sealed class EkycOptions
{
    public const string SectionName = "Ekyc";

    /// <summary>
    /// Bật (mặc định) thì phải xác minh danh tính bằng CCCD mới tạo được doanh nghiệp và hợp đồng. Tắt chỉ để thử luồng
    /// trên máy phát triển: coi như ai cũng đã xác minh và lấy họ tên tài khoản làm người đại diện khi chưa có eKYC.
    /// </summary>
    public bool Required { get; init; } = true;
}
