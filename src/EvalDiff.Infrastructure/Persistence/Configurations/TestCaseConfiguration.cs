using EvalDiff.Domain.Datasets;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EvalDiff.Infrastructure.Persistence.Configurations;

public sealed class TestCaseConfiguration : IEntityTypeConfiguration<TestCase>
{
    public void Configure(EntityTypeBuilder<TestCase> builder)
    {
        builder.ToTable("test_cases");
        builder.HasKey(tc => tc.Id);
        builder.Property(tc => tc.Id).ValueGeneratedNever();

        builder.Property(tc => tc.Input)
            .IsRequired();

        builder.HasIndex(tc => tc.DatasetId);
    }
}
