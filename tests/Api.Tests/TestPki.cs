using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TrustSign.Application.Modules.Media;
using TrustSign.Application.Modules.Pki;
using TrustSign.Domain.Entities.Pki;
using TrustSign.Domain.IRepositories.Pki;

namespace TrustSign.Api.Tests;

/// <summary>PKI nội bộ thật (khóa RSA, chứng thư X.509) chạy trên kho nhớ tạm, mỗi test một CA riêng.</summary>
internal sealed class TestPki
{
    public TestPki(TimeProvider clock)
    {
        Repository = new InMemoryPkiRepository();
        InternalCertificateAuthority ca = new(Repository, new AesMediaCipher(Options.Create(new MediaOptions())), clock, new CaKeyCache());
        Certificates = new InternalCaSigningCertificateProvider(ca, Repository, clock);
        Verifier = new PdfSignatureVerifier(ca, Repository, NullLogger<PdfSignatureVerifier>.Instance);
        Service = new PkiService(ca, Repository, new InMemoryAuditLogger(clock), clock);
    }

    public InMemoryPkiRepository Repository { get; }

    public ISigningCertificateProvider Certificates { get; }

    public IPdfSignatureVerifier Verifier { get; }

    public IPkiService Service { get; }
}

internal sealed class InMemoryPkiRepository : IPkiRepository
{
    public List<CertificateAuthority> Authorities { get; } = [];

    public List<IssuedCertificate> Issued { get; } = [];

    public Task<CertificateAuthority?> FindAuthorityAsync(string name, CancellationToken cancel) =>
        Task.FromResult(Authorities.FirstOrDefault(a => a.Name == name));

    public Task AddAuthorityAsync(CertificateAuthority authority, CancellationToken cancel)
    {
        Authorities.Add(authority);
        return Task.CompletedTask;
    }

    public void AddIssued(IssuedCertificate certificate) => Issued.Add(certificate);

    public Task<IssuedCertificate?> FindIssuedBySerialAsync(string serialNumber, CancellationToken cancel) =>
        Task.FromResult(Issued.FirstOrDefault(c => c.SerialNumber == serialNumber));

    public Task<IReadOnlyList<IssuedCertificate>> ListIssuedBySerialsAsync(IReadOnlyCollection<string> serialNumbers, CancellationToken cancel) =>
        Task.FromResult<IReadOnlyList<IssuedCertificate>>(Issued.Where(c => serialNumbers.Contains(c.SerialNumber)).ToList());

    public Task<IReadOnlyList<IssuedCertificate>> ListIssuedAsync(int limit, CancellationToken cancel) =>
        Task.FromResult<IReadOnlyList<IssuedCertificate>>(Issued.OrderByDescending(c => c.IssuedAt).Take(limit).ToList());

    public Task<(int Issued, int Revoked)> CountIssuedAsync(CancellationToken cancel) =>
        Task.FromResult((Issued.Count, Issued.Count(c => c.IsRevoked)));

    public Task SaveChangesAsync(CancellationToken cancel) => Task.CompletedTask;
}
