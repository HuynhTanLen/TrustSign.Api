using Microsoft.EntityFrameworkCore;
using TrustSign.Domain.Entities.Pki;
using TrustSign.Domain.IRepositories.Pki;

namespace TrustSign.Domain.Repositories.Pki;

internal sealed class EfPkiRepository(TrustSignDbContext db) : IPkiRepository
{
    public Task<CertificateAuthority?> FindAuthorityAsync(string name, CancellationToken cancel) =>
        db.CertificateAuthorities.AsNoTracking().FirstOrDefaultAsync(a => a.Name == name, cancel);

    public async Task AddAuthorityAsync(CertificateAuthority authority, CancellationToken cancel)
    {
        db.CertificateAuthorities.Add(authority);
        await db.SaveChangesAsync(cancel);
    }

    public void AddIssued(IssuedCertificate certificate) => db.IssuedCertificates.Add(certificate);

    public Task<IssuedCertificate?> FindIssuedBySerialAsync(string serialNumber, CancellationToken cancel) =>
        db.IssuedCertificates.FirstOrDefaultAsync(c => c.SerialNumber == serialNumber, cancel);

    public async Task<IReadOnlyList<IssuedCertificate>> ListIssuedBySerialsAsync(
        IReadOnlyCollection<string> serialNumbers,
        CancellationToken cancel) =>
        await db.IssuedCertificates.AsNoTracking().Where(c => serialNumbers.Contains(c.SerialNumber)).ToListAsync(cancel);

    public async Task<IReadOnlyList<IssuedCertificate>> ListIssuedAsync(int limit, CancellationToken cancel) =>
        await db.IssuedCertificates.AsNoTracking().OrderByDescending(c => c.IssuedAt).Take(limit).ToListAsync(cancel);

    public async Task<(int Issued, int Revoked)> CountIssuedAsync(CancellationToken cancel) =>
        (await db.IssuedCertificates.CountAsync(cancel), await db.IssuedCertificates.CountAsync(c => c.RevokedAt != null, cancel));

    public Task SaveChangesAsync(CancellationToken cancel) => db.SaveChangesAsync(cancel);
}
