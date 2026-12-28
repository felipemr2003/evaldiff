using EvalDiff.Domain.Calibration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EvalDiff.Infrastructure.Persistence.Configurations;

public sealed class JudgeCalibrationRunConfiguration : IEntityTypeConfiguration<JudgeCalibrationRun>
{
    public void Configure(EntityTypeBuilder<JudgeCalibrationRun> builder)
    {
        builder.ToTable("judge_calibration_runs");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();

        builder.Property(r => r.DatasetName)
            .HasMaxLength(150)
            .IsRequired();

        builder.Property(r => r.JudgeModel)
            .HasMaxLength(150)
            .IsRequired();

        builder.Property(r => r.AgreementBand)
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(r => r.TotalCostUsd)
            .HasPrecision(18, 8);

        builder.Property(r => r.SamplesJson)
            .HasColumnType("jsonb")
            .HasDefaultValueSql("'[]'::jsonb")
            .IsRequired();

        builder.HasIndex(r => r.CreatedAt);
        builder.HasIndex(r => new { r.JudgeModel, r.CreatedAt });
    }
}
