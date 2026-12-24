namespace TrustSign.Common.Errors;

/// <summary>Danh mục lỗi nghiệp vụ của module Signing (F06–F08).</summary>
public static class SigningErrors
{
    public static readonly Error TokenInvalid =
        Error.NotFound("Signing.TokenInvalid", "Liên kết ký không hợp lệ hoặc đã hết hạn.");

    public static readonly Error OtpRequired =
        Error.Validation("Signing.OtpRequired", "Vui lòng xác thực mã OTP trước khi ký hoặc từ chối hợp đồng.");

    public static readonly Error OtpEmailFailed =
        Error.Validation("Signing.OtpEmailFailed", "Không gửi được email chứa mã OTP. Vui lòng thử lại sau ít phút.");

    public static readonly Error SavedSignatureNotFound =
        Error.NotFound("Signing.SavedSignatureNotFound", "Không tìm thấy chữ ký mẫu.");

    public static readonly Error SavedSignatureLabelInvalid =
        Error.Validation("Signing.SavedSignatureLabelInvalid", "Tên chữ ký mẫu không được để trống và tối đa 60 ký tự.");

    public static readonly Error SavedSignatureLimitReached =
        Error.Conflict("Signing.SavedSignatureLimitReached", "Mỗi tài khoản lưu tối đa 10 chữ ký mẫu. Hãy xóa bớt chữ ký cũ.");

    public static readonly Error SignatureImageInvalid =
        Error.Validation("Signing.SignatureImageInvalid", "Vui lòng vẽ chữ ký (ảnh PNG, tối đa 512 KB) trước khi ký.");

    public static readonly Error ConsentRequired =
        Error.Validation("Signing.ConsentRequired", "Vui lòng xác nhận đã đọc toàn bộ hợp đồng và đồng ý trước khi ký.");
}
