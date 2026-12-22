using EvalDiff.Application.Common.Abstractions;
using EvalDiff.Domain.Datasets;
using EvalDiff.Domain.Evaluations;
using Microsoft.EntityFrameworkCore;

namespace EvalDiff.Infrastructure.Persistence;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options)
    : DbContext(options), IUnitOfWork
{
    public DbSet<Dataset> Datasets => Set<Dataset>();
    public DbSet<TestCase> TestCases => Set<TestCase>();
    public DbSet<EvalRun> EvalRuns => Set<EvalRun>();
    public DbSet<EvalCaseResult> EvalCaseResults => Set<EvalCaseResult>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
        base.OnModelCreating(modelBuilder);
    }
}
