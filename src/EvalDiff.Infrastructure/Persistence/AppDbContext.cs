using EvalDiff.Application.Common.Abstractions;
using EvalDiff.Domain.Calibration;
using EvalDiff.Domain.Datasets;
using EvalDiff.Domain.Evaluations;
using EvalDiff.Domain.Security;
using Microsoft.EntityFrameworkCore;

namespace EvalDiff.Infrastructure.Persistence;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options)
    : DbContext(options), IUnitOfWork
{
    public DbSet<Dataset> Datasets => Set<Dataset>();
    public DbSet<TestCase> TestCases => Set<TestCase>();
    public DbSet<EvalRun> EvalRuns => Set<EvalRun>();
    public DbSet<EvalCaseResult> EvalCaseResults => Set<EvalCaseResult>();
    public DbSet<RedTeamRun> RedTeamRuns => Set<RedTeamRun>();
    public DbSet<RedTeamAttempt> RedTeamAttempts => Set<RedTeamAttempt>();
    public DbSet<JudgeCalibrationRun> JudgeCalibrationRuns => Set<JudgeCalibrationRun>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
        base.OnModelCreating(modelBuilder);
    }
}
