using TrustSign.Common;

namespace TrustSign.Application.Modules.Signing;

/// <summary>Chữ ký mẫu của người dùng đang đăng nhập (F27). Mọi thao tác chỉ chạm chữ ký của chính người đó.</summary>
public interface ISavedSignatureService
{
    Task<IReadOnlyList<SavedSignatureDto>> ListAsync(Guid userId, CancellationToken cancel);

    /// <summary>Chữ ký đầu tiên tự thành mặc định.</summary>
    Task<Result<SavedSignatureDto>> CreateAsync(Guid userId, CreateSavedSignatureRequestDto request, CancellationToken cancel);

    Task<Result> SetDefaultAsync(Guid userId, Guid signatureId, CancellationToken cancel);

    /// <summary>Xóa chữ ký mặc định thì chữ ký mới nhất còn lại thành mặc định.</summary>
    Task<Result> DeleteAsync(Guid userId, Guid signatureId, CancellationToken cancel);
}
