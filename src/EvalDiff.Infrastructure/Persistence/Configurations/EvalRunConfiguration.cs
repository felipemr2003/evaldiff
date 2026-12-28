using EvalDiff.Domain.Evaluations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EvalDiff.Infrastructure.Persistence.Configurations;

public sealed class EvalRunConfiguration : IEntityTypeConfiguration<EvalRun>
{
    public void Configure(EntityTypeBuilder<EvalRun> builder)
    {
        builder.ToTable("eval_runs");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();

        builder.Property(r => r.ModelName)
            .HasMaxLength(150)
            .IsRequired();

        builder.Property(r => r.PromptVersion)
            .HasMaxLength(100)
            .IsRequired();

        builder.Property(r => r.Status)
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(r => r.TotalCostUsd)
            .HasPrecision(18, 8);

        builder.Property(r => r.TrialsPerCase)
            .HasDefaultValue(1);

        builder.Property(r => r.Temperature)
            .HasDefaultValue(0.0);

        builder.Property(r => r.PassAtKRate)
            .HasDefaultValue(0.0);

        builder.Property(r => r.PassAllKRate)
            .HasDefaultValue(0.0);

        builder.Property(r => r.FlakyCaseCount)
            .HasDefaultValue(0);

        builder.HasMany(r => r.Results)
            .WithOne()
            .HasForeignKey(res => res.EvalRunId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation(r => r.Results)
            .UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(r => r.DatasetId);
    }
}
