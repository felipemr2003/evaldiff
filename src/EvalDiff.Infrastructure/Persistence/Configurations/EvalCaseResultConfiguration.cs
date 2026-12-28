using EvalDiff.Domain.Evaluations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EvalDiff.Infrastructure.Persistence.Configurations;

public sealed class EvalCaseResultConfiguration : IEntityTypeConfiguration<EvalCaseResult>
{
    public void Configure(EntityTypeBuilder<EvalCaseResult> builder)
    {
        builder.ToTable("eval_case_results");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();

        builder.Property(r => r.ActualOutput)
            .IsRequired();

        builder.Property(r => r.CostUsd)
            .HasPrecision(18, 8);

        builder.Property(r => r.VerdictsJson)
            .HasColumnType("jsonb")
            .IsRequired();

        builder.Property(r => r.TraceJson)
            .HasColumnType("jsonb")
            .HasDefaultValueSql("'[]'::jsonb")
            .IsRequired();

        builder.Property(r => r.TrialCount)
            .HasDefaultValue(1);

        builder.Property(r => r.PassedTrials)
            .HasDefaultValue(0);

        builder.Property(r => r.TrialPassRate)
            .HasDefaultValue(0.0);

        builder.Property(r => r.IsFlaky)
            .HasDefaultValue(false);

        builder.Property(r => r.TrialsJson)
            .HasColumnType("jsonb")
            .HasDefaultValueSql("'[]'::jsonb")
            .IsRequired();

        builder.HasIndex(r => r.EvalRunId);
        builder.HasIndex(r => r.TestCaseId);
    }
}
