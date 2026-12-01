using TrustSign.Domain.Entities.Signing;

namespace TrustSign.Domain.IRepositories.Signing;

public interface ISavedSignatureRepository
{
    /// <summary>Chữ ký mẫu của người dùng, mới nhất trước.</summary>
    Task<IReadOnlyList<SavedSignature>> ListByUserAsync(Guid userId, CancellationToken cancel);

    Task AddAsync(SavedSignature signature, CancellationToken cancel);

    void Remove(SavedSignature signature);

    Task SaveChangesAsync(CancellationToken cancel);
}
