using TrustSign.Application.Modules.Pki;

namespace TrustSign.Api.Tests;

/// <summary>F14: quản trị viên xem danh sách chứng thư đã cấp và thông tin CA nội bộ.</summary>
public sealed class CertificateListTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private readonly TestPki _pki = new(TimeProvider.System);

    [Fact]
    public async Task Lists_issued_certificates_with_revocation_and_the_internal_ca()
    {
        Guid tenantId = Guid.NewGuid();
        await _pki.Certificates.IssueAsync(new SignerSubject("Huỳnh Tấn Huy", "huy@test.vn", null, tenantId, Guid.NewGuid(), Guid.NewGuid()), Cancel);
        await _pki.Certificates.IssueAsync(new SignerSubject("Huỳnh Tấn Lên", "len@test.vn", null, tenantId, Guid.NewGuid(), Guid.NewGuid()), Cancel);
        string revoked = _pki.Repository.Issued.Single(c => c.Email == "len@test.vn").SerialNumber;
        Assert.True((await _pki.Service.RevokeAsync(Guid.NewGuid(), revoked, "Lộ khóa", Cancel)).IsSuccess);

        CertificateListDto list = await _pki.Service.ListCertificatesAsync(Cancel);

        Assert.Equal("Chu Tin Root CA", list.Authority.RootName);
        Assert.Equal("Chu Tin Issuing CA 1", list.Authority.IssuingName);
        Assert.Equal("RSA-2048 / SHA-256withRSA", list.Authority.Algorithm);
        Assert.Equal(2, list.Items.Count);
        IssuedCertificateDto len = Assert.Single(list.Items, c => c.Serial == revoked);
        Assert.Equal(("Huỳnh Tấn Lên", "len@test.vn", tenantId, true, "Lộ khóa"), (len.Subject, len.SubjectEmail, len.TenantId, len.Revoked, len.RevokeReason));
        Assert.True(len.ValidTo > len.ValidFrom);
        Assert.False(Assert.Single(list.Items, c => c.Serial != revoked).Revoked);
    }
}
