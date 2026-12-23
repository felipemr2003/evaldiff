using EvalDiff.Domain.Datasets;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EvalDiff.Infrastructure.Persistence.Configurations;

public sealed class DatasetConfiguration : IEntityTypeConfiguration<Dataset>
{
    public void Configure(EntityTypeBuilder<Dataset> builder)
    {
        builder.ToTable("datasets");
        builder.HasKey(d => d.Id);
        builder.Property(d => d.Id).ValueGeneratedNever();

        builder.Property(d => d.Name)
            .HasMaxLength(200)
            .IsRequired();

        builder.Property(d => d.Description)
            .HasMaxLength(1000)
            .IsRequired();

        builder.HasMany(d => d.TestCases)
            .WithOne()
            .HasForeignKey(tc => tc.DatasetId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation(d => d.TestCases)
            .UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}
