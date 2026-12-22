using EvalDiff.Core.Entities;
using EvalDiff.Core.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace EvalDiff.Infra.Persistence;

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
