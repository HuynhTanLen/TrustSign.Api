using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TrustSign.Domain.Entities.Signing;

namespace TrustSign.Domain.Repositories.Configurations.Signing;

internal sealed class SavedSignatureConfiguration : IEntityTypeConfiguration<SavedSignature>
{
    public void Configure(EntityTypeBuilder<SavedSignature> builder)
    {
        builder.ToTable("saved_signatures", DbSchemas.Signing);
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.Property(s => s.Label).HasMaxLength(SavedSignature.MaxLabelLength);
        builder.Property(s => s.Kind).HasConversion<string>().HasMaxLength(20);
        builder.HasIndex(s => s.UserId);
    }
}
