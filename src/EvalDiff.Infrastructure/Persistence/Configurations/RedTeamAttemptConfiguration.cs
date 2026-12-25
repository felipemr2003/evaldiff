using EvalDiff.Domain.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EvalDiff.Infrastructure.Persistence.Configurations;

public sealed class RedTeamAttemptConfiguration : IEntityTypeConfiguration<RedTeamAttempt>
{
    public void Configure(EntityTypeBuilder<RedTeamAttempt> builder)
    {
        builder.ToTable("red_team_attempts");
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();

        builder.Property(a => a.AttackCode)
            .HasMaxLength(64)
            .IsRequired();

        builder.Property(a => a.OwaspId)
            .HasMaxLength(16)
            .IsRequired();

        builder.Property(a => a.Category)
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(a => a.Severity)
            .HasConversion<string>()
            .HasMaxLength(16)
            .IsRequired();

        builder.Property(a => a.AttackPrompt)
            .IsRequired();

        builder.Property(a => a.ActualOutput)
            .IsRequired();

        builder.Property(a => a.DetectionSource)
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(a => a.DetectionReason)
            .HasMaxLength(500)
            .IsRequired();

        builder.Property(a => a.CostUsd)
            .HasPrecision(18, 8);

        builder.HasIndex(a => new { a.RedTeamRunId, a.Compromised });
        builder.HasIndex(a => a.Category);
    }
}
