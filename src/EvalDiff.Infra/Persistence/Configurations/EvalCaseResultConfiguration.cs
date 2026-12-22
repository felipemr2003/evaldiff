using EvalDiff.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EvalDiff.Infra.Persistence.Configurations;

public sealed class EvalCaseResultConfiguration : IEntityTypeConfiguration<EvalCaseResult>
{
    public void Configure(EntityTypeBuilder<EvalCaseResult> builder)
    {
        builder.ToTable("eval_case_results");
        builder.HasKey(r => r.Id);

        builder.Property(r => r.ActualOutput)
            .IsRequired();

        builder.Property(r => r.CostUsd)
            .HasPrecision(18, 8);

        builder.Property(r => r.VerdictsJson)
            .HasColumnType("jsonb")
            .IsRequired();

        builder.HasIndex(r => r.EvalRunId);
        builder.HasIndex(r => r.TestCaseId);
    }
}
