using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TrustSign.Domain.Entities.Pki;

namespace TrustSign.Domain.Repositories.Configurations.Pki;

internal sealed class CertificateAuthorityConfiguration : IEntityTypeConfiguration<CertificateAuthority>
{
    public void Configure(EntityTypeBuilder<CertificateAuthority> builder)
    {
        builder.ToTable("certificate_authorities", DbSchemas.Pki);
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.Property(a => a.Name).HasMaxLength(20);
        builder.HasIndex(a => a.Name).IsUnique();
    }
}

internal sealed class IssuedCertificateConfiguration : IEntityTypeConfiguration<IssuedCertificate>
{
    public void Configure(EntityTypeBuilder<IssuedCertificate> builder)
    {
        builder.ToTable("issued_certificates", DbSchemas.Pki);
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();
        builder.Property(c => c.SerialNumber).HasMaxLength(64);
        builder.Property(c => c.SubjectName).HasMaxLength(200);
        builder.Property(c => c.Email).HasMaxLength(254);
        builder.Property(c => c.RevokeReason).HasMaxLength(500);
        builder.Ignore(c => c.IsRevoked);

        builder.HasIndex(c => c.SerialNumber).IsUnique();
        builder.HasIndex(c => c.ContractId);
    }
}
