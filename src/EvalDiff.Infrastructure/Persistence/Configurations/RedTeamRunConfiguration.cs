using EvalDiff.Domain.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EvalDiff.Infrastructure.Persistence.Configurations;

public sealed class RedTeamRunConfiguration : IEntityTypeConfiguration<RedTeamRun>
{
    public void Configure(EntityTypeBuilder<RedTeamRun> builder)
    {
        builder.ToTable("red_team_runs");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();

        builder.Property(r => r.ModelName)
            .HasMaxLength(150)
            .IsRequired();

        builder.Property(r => r.PromptVersion)
            .HasMaxLength(100)
            .IsRequired();

        builder.Property(r => r.SystemPrompt)
            .IsRequired();

        builder.Property(r => r.CanaryToken)
            .HasMaxLength(80)
            .IsRequired();

        builder.Property(r => r.Status)
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(r => r.TotalCostUsd)
            .HasPrecision(18, 8);

        builder.Property(r => r.FailureReason)
            .HasMaxLength(500);

        builder.HasMany(r => r.Attempts)
            .WithOne()
            .HasForeignKey(a => a.RedTeamRunId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation(r => r.Attempts)
            .UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(r => r.CreatedAt);
        builder.HasIndex(r => new { r.ModelName, r.PromptVersion, r.CreatedAt });
    }
}
