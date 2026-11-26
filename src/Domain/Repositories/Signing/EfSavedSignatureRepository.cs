using Microsoft.EntityFrameworkCore;
using TrustSign.Domain.Entities.Signing;
using TrustSign.Domain.IRepositories.Signing;

namespace TrustSign.Domain.Repositories.Signing;

internal sealed class EfSavedSignatureRepository(TrustSignDbContext db) : ISavedSignatureRepository
{
    public async Task<IReadOnlyList<SavedSignature>> ListByUserAsync(Guid userId, CancellationToken cancel) =>
        await db.SavedSignatures.Where(s => s.UserId == userId).OrderByDescending(s => s.CreatedAt).ToListAsync(cancel);

    public async Task AddAsync(SavedSignature signature, CancellationToken cancel) =>
        await db.SavedSignatures.AddAsync(signature, cancel);

    public void Remove(SavedSignature signature) => db.SavedSignatures.Remove(signature);

    public Task SaveChangesAsync(CancellationToken cancel) => db.SaveChangesAsync(cancel);
}
